using System.Globalization;
using System.Security.Cryptography;
using Npgsql;

namespace PostgresHmacFeasibility;

internal static class Program
{
    private const string BootstrapRole = "c3a2a_bootstrap";

    private static int Main(string[] arguments)
    {
        var stage = "isolation";
        try
        {
            Checks.Require(arguments.Length == 3 && Console.IsInputRedirected, "Launch through Run-Spike.ps1.");
            Checks.Require(int.TryParse(arguments[0], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port is > 1024 and <= 65535, "Invalid isolated port.");
            Checks.Require(Guid.TryParseExact(arguments[1], "N", out var runId) && runId != Guid.Empty,
                "Invalid isolated run identity.");
            var dataPath = Path.GetFullPath(arguments[2]);
            var runDirectory = Directory.GetParent(dataPath);
            Checks.Require(Path.GetFileName(dataPath) == "data" && runDirectory?.Name == $"c1-c3a2a-{runId:N}"
                && File.Exists(Path.Combine(dataPath, "PG_VERSION")), "Invalid disposable data directory.");
            var password = Console.ReadLine();
            Checks.Require(password?.Length == 64 && password.All(Uri.IsHexDigit), "Missing bootstrap SCRAM credential.");

            var database = $"c3a2a_{runId:N}";
            var target = new NpgsqlConnectionStringBuilder
            {
                Host = "127.0.0.1",
                Port = port,
                Database = "postgres",
                Username = BootstrapRole,
                Password = password,
                Pooling = false,
                SslMode = SslMode.Disable,
                GssEncryptionMode = GssEncryptionMode.Disable,
                Options = "-c search_path=pg_catalog",
                RequireAuth = "ScramSHA256",
                Timeout = 5,
                CommandTimeout = 10,
                IncludeErrorDetail = false,
                LogParameters = false
            };
            using (var bootstrap = Open(target))
            {
                AssertCluster(bootstrap, port, dataPath);
                Execute(bootstrap, $"CREATE DATABASE {database} TEMPLATE template0");
                Execute(bootstrap, $"COMMENT ON DATABASE {database} IS 'c3a2a-synthetic-{runId:N}'");
            }

            target.Database = database;
            using var connection = Open(target);
            AssertCluster(connection, port, dataPath);
            using (var marker = new NpgsqlCommand("""
                SELECT pg_catalog.shobj_description(oid, 'pg_database')
                FROM pg_catalog.pg_database WHERE datname = current_database()
                """, connection))
                Checks.Require((string?)marker.ExecuteScalar() == $"c3a2a-synthetic-{runId:N}",
                    "Disposable database marker mismatch.");
            Console.WriteLine("PASS PostgreSQL 18.7 fresh SCRAM loopback cluster and logging attestation");

            stage = "pgcrypto availability";
            Execute(connection, """
                CREATE SCHEMA c3a2a_crypto;
                REVOKE ALL ON SCHEMA c3a2a_crypto FROM PUBLIC;
                CREATE EXTENSION pgcrypto WITH SCHEMA c3a2a_crypto;
                REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA c3a2a_crypto FROM PUBLIC;
                """);
            using (var extension = new NpgsqlCommand("""
                SELECT e.extversion FROM pg_catalog.pg_extension AS e
                JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
                WHERE e.extname = 'pgcrypto' AND n.nspname = 'c3a2a_crypto'
                """, connection))
            {
                var version = extension.ExecuteScalar() as string;
                Checks.Require(version is not null, "The isolated database does not have pgcrypto.");
                Console.WriteLine($"PASS pgcrypto extension {version}");
            }

            stage = "HMAC and canonical vectors";
            RunProofVectors(connection, Path.Combine(runDirectory!.FullName, "postgres.log"));

            stage = "role boundary";
            var roles = RoleBoundaryTests.Run(connection);
            Console.WriteLine($"PASS isolated SCRAM role boundary ({roles} cases)");

            stage = "transaction metadata";
            var transactions = TransactionMetadataTests.Run(connection, target);
            Console.WriteLine($"PASS synthetic transaction metadata ({transactions} cases)");
            return 0;
        }
        catch (TestFailure failure)
        {
            Console.Error.WriteLine($"FAIL {stage}: {failure.Message}");
            return 1;
        }
        catch (Exception)
        {
            // Error detail and stack traces may contain connection settings or parameter material.
            Console.Error.WriteLine($"FAIL {stage}: provider details suppressed.");
            return 1;
        }
    }

    private static void RunProofVectors(NpgsqlConnection connection, string log)
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var wrongKey = RandomNumberGenerator.GetBytes(32);
        try
        {
            var cases = ProofVectorTests.Run(connection, key, wrongKey);
            Console.WriteLine($"PASS .NET/pgcrypto HMAC and canonical vectors ({cases} cases)");
        }
        catch (TestFailure failure)
        {
            Console.Error.WriteLine($"FAIL vector assertion: {failure.Message}");
            throw;
        }
        finally
        {
            try
            {
                Checks.LogContainsNoKey(log, key, wrongKey);
                Console.WriteLine("PASS no runtime HMAC key representation in the PostgreSQL log");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(key);
                CryptographicOperations.ZeroMemory(wrongKey);
            }
        }
    }

    internal static NpgsqlConnection Open(NpgsqlConnectionStringBuilder target)
    {
        var connection = new NpgsqlConnection(target.ConnectionString);
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void AssertCluster(NpgsqlConnection connection, int port, string dataPath)
    {
        using var command = new NpgsqlCommand("""
            SELECT pg_catalog.current_setting('data_directory'),
                   pg_catalog.host(pg_catalog.inet_server_addr()) = '127.0.0.1'
                     AND pg_catalog.host(pg_catalog.inet_client_addr()) = '127.0.0.1'
                     AND pg_catalog.inet_server_port() = $1
                     AND pg_catalog.current_setting('listen_addresses') = '127.0.0.1'
                     AND pg_catalog.current_setting('server_version_num') = '180007'
                     AND pg_catalog.current_setting('is_superuser') = 'on'
                     AND pg_catalog.current_setting('password_encryption') = 'scram-sha-256'
                     AND session_user = 'c3a2a_bootstrap'
                     AND NOT pg_catalog.pg_is_in_recovery()
                     AND EXISTS (
                         SELECT FROM pg_catalog.pg_hba_file_rules
                         WHERE type = 'host' AND address = '127.0.0.1'
                           AND auth_method = 'scram-sha-256' AND error IS NULL)
                     AND NOT EXISTS (
                         SELECT FROM pg_catalog.pg_hba_file_rules
                         WHERE error IS NOT NULL OR auth_method <> 'scram-sha-256'),
                   pg_catalog.current_setting('log_statement') = 'none'
                     AND pg_catalog.current_setting('log_parameter_max_length') = '0'
                     AND pg_catalog.current_setting('log_parameter_max_length_on_error') = '0'
                     AND pg_catalog.current_setting('log_min_error_statement') = 'panic'
                     AND pg_catalog.current_setting('log_min_messages') = 'panic'
                     AND pg_catalog.current_setting('log_min_duration_statement') = '-1'
                     AND pg_catalog.current_setting('log_duration') = 'off'
                     AND pg_catalog.current_setting('log_destination') = 'stderr'
                     AND pg_catalog.current_setting('logging_collector') = 'off'
                     AND pg_catalog.current_setting('log_min_duration_sample') = '-1'
                     AND pg_catalog.current_setting('log_transaction_sample_rate') = '0'
                     AND pg_catalog.current_setting('debug_print_parse') = 'off'
                     AND pg_catalog.current_setting('debug_print_rewritten') = 'off'
                     AND pg_catalog.current_setting('debug_print_plan') = 'off'
                     AND pg_catalog.current_setting('shared_preload_libraries') = ''
                     AND pg_catalog.current_setting('session_preload_libraries') = ''
                     AND pg_catalog.current_setting('local_preload_libraries') = ''
            """, connection);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = port });
        using var row = command.ExecuteReader();
        Checks.Require(row.Read() && row.GetBoolean(1)
            && string.Equals(Path.GetFullPath(row.GetString(0)), dataPath, StringComparison.OrdinalIgnoreCase),
            "Server is outside the disposable PostgreSQL 18.7 cluster.");
        Checks.Require(row.GetBoolean(2), "Required parameter and statement logging controls are absent.");
    }

    internal static void Execute(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null)
    {
        using var command = new NpgsqlCommand(sql, connection, transaction);
        command.ExecuteNonQuery();
    }
}
