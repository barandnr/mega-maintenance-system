using System.Security.Cryptography;
using Npgsql;

namespace PostgresHmacFeasibility;

internal static class RoleBoundaryTests
{
    private const int TimeoutSeconds = 5;
    private const string PermissionDenied = PostgresErrorCodes.InsufficientPrivilege;

    internal static int Run(NpgsqlConnection admin)
    {
        var settings = new NpgsqlConnectionStringBuilder(admin.ConnectionString);
        const string databasePrefix = "c3a2a_";
        var database = admin.Database;
        if (!database.StartsWith(databasePrefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(database[databasePrefix.Length..], "N", out var runId)
            || database != databasePrefix + runId.ToString("N")
            || settings.Host != "127.0.0.1" || settings.Port < 1024 || settings.Pooling
            || settings.LogParameters || settings.IncludeErrorDetail)
            throw new TestFailure("Role fixture connection isolation");

        var passed = 0;
        void Check(bool condition, string label)
        {
            if (!condition)
                throw new TestFailure(label);

            passed++;
        }

        Check(Equals(true, Scalar(admin, """
            SELECT current_database() = $1 AND inet_server_port() = $2
                AND inet_server_addr() = inet '127.0.0.1' AND inet_client_addr() = inet '127.0.0.1'
                AND current_user = session_user AND NOT pg_is_in_recovery()
                AND EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper)
                AND current_setting('server_version_num') = '180007'
                AND current_setting('log_statement') = 'none'
                AND current_setting('log_parameter_max_length') = '0'
                AND current_setting('log_parameter_max_length_on_error') = '0'
                AND current_setting('log_min_error_statement') = 'panic'
                AND current_setting('log_min_messages') = 'panic'
                AND EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = 'c3a2a_crypto')
                AND shobj_description(d.oid, 'pg_database') = $3
            FROM pg_database d WHERE d.datname = current_database()
            """, database, settings.Port, "c3a2a-synthetic-" + runId.ToString("N"))),
            "Role fixture target and logging isolation");

        // The database UUID supplies a validated lowercase hex identifier suffix.
        var executor = new Login("c3a2a_executor_" + runId.ToString("N"));
        var observer = new Login("c3a2a_observer_" + runId.ToString("N"));
        var lifecycle = new Login("c3a2a_lifecycle_" + runId.ToString("N"));
        var general = new Login("c3a2a_general_" + runId.ToString("N"));
        var owner = "c3a2a_verifier_owner_" + runId.ToString("N");
        Login[] logins = [executor, observer, lifecycle, general];
        Install(admin, database, logins, owner, executor.Name, observer.Name, lifecycle.Name);

        Check(Equals(true, Scalar(admin, ExactGrants, executor.Name, observer.Name, lifecycle.Name, owner)),
            "Role fixture exact grants and invoker ownership");
        Check(Equals(2L, Scalar(admin, """
            SELECT count(*)
            FROM pg_default_acl d JOIN pg_roles r ON r.oid = d.defaclrole
            WHERE d.defaclnamespace = 0 AND d.defaclobjtype = 'f'
                AND r.rolname::text IN (current_user::text, $1)
                AND NOT EXISTS (
                    SELECT FROM aclexplode(d.defaclacl) a
                    WHERE a.grantee = 0 AND a.privilege_type = 'EXECUTE')
            """, owner)), "Both fixture creator and verifier owner lack default PUBLIC function EXECUTE");
        Check(Equals(true, Scalar(admin, """
            SELECT count(*) = 4 AND bool_and(rolpassword LIKE 'SCRAM-SHA-256$4096:%')
            FROM pg_authid WHERE rolname::text IN ($1, $2, $3, $4)
            """, executor.Name, observer.Name, lifecycle.Name, general.Name)), "Login credentials use stored SCRAM verifiers");
        Check(Equals(true, Scalar(admin, """
            SELECT NOT (rolcanlogin OR rolinherit OR rolcreaterole OR rolcreatedb
                        OR rolreplication OR rolsuper OR rolbypassrls)
                AND rolpassword IS NULL
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid OR m.roleid = r.oid)
            FROM pg_authid r WHERE rolname = $1
            """, owner)), "Verifier owner has no login or membership path");

        Check(RejectsAction(PostgresErrorCodes.InvalidPassword, () =>
        {
            using var rejected = OpenLogin(database, settings.Port, new Login(executor.Name));
        }), "Incorrect executor SCRAM password rejected");

        using var executorConnection = OpenLogin(database, settings.Port, executor);
        using var observerConnection = OpenLogin(database, settings.Port, observer);
        using var lifecycleConnection = OpenLogin(database, settings.Port, lifecycle);
        using var generalConnection = OpenLogin(database, settings.Port, general);

        var connections = new[] { executorConnection, observerConnection, lifecycleConnection, generalConnection };
        for (var index = 0; index < connections.Length; index++)
        {
            var connection = connections[index];
            Check(Equals(true, Scalar(connection, """
                SELECT current_user = session_user AND current_user = $1
                    AND rolcanlogin AND NOT (rolinherit OR rolcreaterole OR rolcreatedb
                                            OR rolreplication OR rolsuper OR rolbypassrls)
                    AND has_database_privilege(current_database(), 'CONNECT')
                    AND NOT has_database_privilege(current_database(), 'CREATE,TEMP')
                    AND NOT has_schema_privilege('public', 'CREATE')
                    AND NOT has_schema_privilege('c3a2a_acl', 'CREATE')
                    AND NOT has_schema_privilege('c3a2a_crypto', 'USAGE')
                    AND has_schema_privilege('c3a2a_acl', 'USAGE') = $2
                    AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.member = r.oid OR m.roleid = r.oid)
                FROM pg_roles r WHERE rolname = current_user
                """, logins[index].Name, index < connections.Length - 1)), "SCRAM login effective role restrictions");
            Check(Rejects(connection, $"SET ROLE {owner}"), "Login cannot assume verifier owner");
            Check(Rejects(connection, "CREATE TEMP TABLE shadow_probe(value text)"), "Login cannot create temporary objects");
            Check(Rejects(connection, "SELECT c3a2a_acl.hidden_probe()"), "Login cannot execute hidden probe");
            Check(Rejects(connection, "SELECT sentinel FROM c3a2a_acl.registry"), "Login cannot read registry sentinel");
            Check(Rejects(connection, "INSERT INTO c3a2a_acl.evidence VALUES ('synthetic-actor')"),
                "Login cannot create evidence");
        }

        Check(Equals("open", Scalar(executorConnection, "SELECT c3a2a_acl.open_attempt_probe()")),
            "Executor can call open attempt probe");
        Check(Equals("execute", Scalar(executorConnection, "SELECT c3a2a_acl.execute_read_probe()")),
            "Executor can call execute read probe");
        Check(Rejects(executorConnection, "SELECT c3a2a_acl.observe_commit_probe()"), "Executor cannot call observer probe");
        Check(Rejects(executorConnection, $"SET ROLE {observer.Name}"), "Executor cannot assume observer role");
        Check(Rejects(executorConnection, "UPDATE c3a2a_acl.registry SET enabled = false"),
            "Executor cannot change lifecycle state");
        Check(Rejects(executorConnection, "CREATE FUNCTION c3a2a_acl.shadow_probe() RETURNS int LANGUAGE sql AS 'SELECT 1'"),
            "Executor cannot create a fixture function");
        Check(Rejects(executorConnection, "CREATE SCHEMA c3a2a_shadow"), "Executor cannot create a schema");

        Check(Equals(false, Scalar(observerConnection, "SELECT c3a2a_acl.observe_commit_probe()")),
            "Observer can call commit probe with no evidence result");
        Check(Rejects(observerConnection, "SELECT c3a2a_acl.open_attempt_probe()"), "Observer cannot call open attempt probe");
        Check(Rejects(observerConnection, "SELECT c3a2a_acl.execute_read_probe()"), "Observer cannot call execute read probe");
        Check(Rejects(observerConnection, "SELECT * FROM c3a2a_acl.evidence"), "Observer cannot directly read evidence");

        Check(Equals("fixture", Scalar(lifecycleConnection, "SELECT entry_id FROM c3a2a_acl.registry")),
            "Lifecycle operator can locate the placeholder entry");
        Check(Execute(lifecycleConnection, "UPDATE c3a2a_acl.registry SET enabled = false WHERE entry_id = 'fixture'") == 1,
            "Lifecycle operator can change only the granted flag");
        Check(Rejects(lifecycleConnection, "UPDATE c3a2a_acl.registry SET sentinel = 'replaced'"),
            "Lifecycle operator cannot change registry sentinel");
        Check(Rejects(lifecycleConnection, "SELECT c3a2a_acl.observe_commit_probe()"),
            "Lifecycle operator cannot call observer probe");

        Check(Rejects(generalConnection, "SELECT c3a2a_acl.open_attempt_probe()"), "General login cannot call open attempt probe");
        Check(Rejects(generalConnection, "SELECT c3a2a_acl.execute_read_probe()"), "General login cannot call execute read probe");
        Check(Rejects(generalConnection, "SELECT c3a2a_acl.observe_commit_probe()"), "General login cannot call observer probe");
        Check(Rejects(generalConnection, $"SET ROLE {executor.Name}"), "General login cannot assume executor role");

        foreach (var connection in new[] { executorConnection, generalConnection })
        {
            Execute(connection, "SET search_path = pg_temp, public, c3a2a_acl, c3a2a_crypto, pg_catalog");
            Check(Equals(true, Scalar(connection, """
                SELECT pg_catalog.set_config('c3a2a.account_id', '3d59df10-20fd-4fb0-86ca-f0a7f2f10051', false)::uuid
                           = '3d59df10-20fd-4fb0-86ca-f0a7f2f10051'::uuid
                   AND pg_catalog.set_config('c3a2a.session_id', 'bcfe947d-ea94-4aeb-b83d-9df58e6307d2', false)::uuid
                           = 'bcfe947d-ea94-4aeb-b83d-9df58e6307d2'::uuid
                """)), "Login can set untrusted account and session GUC values");
            Check(Rejects(connection, "SELECT c3a2a_acl.hidden_probe()"), "Custom search path grants no hidden execution");
            Check(Rejects(connection, "SELECT sentinel FROM c3a2a_acl.registry"), "Custom actor GUC grants no registry read");
            Check(Rejects(connection, """
                INSERT INTO c3a2a_acl.evidence VALUES (
                    current_setting('c3a2a.account_id') || '/' || current_setting('c3a2a.session_id'))
                """), "Custom account and session GUC values grant no evidence write");
        }

        Check(Rejects(executorConnection, "SELECT hidden_probe()"), "Unqualified hidden probe still enforces EXECUTE");
        Check(Equals("open", Scalar(executorConnection, "SELECT open_attempt_probe()")),
            "Custom search path still resolves the permitted probe");
        Check(RejectsAction(PostgresErrorCodes.UndefinedFunction,
            () => _ = Scalar(generalConnection, "SELECT execute_read_probe()")),
            "Custom account and session GUC values cannot resolve the hidden schema's probe");
        Check(Equals(0L, Scalar(admin, "SELECT count(*) FROM c3a2a_acl.evidence")), "Independent session sees no evidence");
        Check(Equals(false, Scalar(admin, "SELECT enabled FROM c3a2a_acl.registry")),
            "Independent session sees permitted lifecycle change");

        using var ownerCheck = admin.BeginTransaction();
        Execute(admin, $"SET LOCAL ROLE {owner}");
        Check(Equals("placeholder only", Scalar(admin, "SELECT sentinel FROM c3a2a_acl.registry")),
            "Verifier owner can read the placeholder column");
        Check(Equals("internal", Scalar(admin, "SELECT c3a2a_acl.hidden_probe()")), "Verifier owner can execute hidden probe");
        ownerCheck.Rollback();
        return passed;
    }

    private static void Install(
        NpgsqlConnection admin, string database, Login[] logins, string owner, string executor, string observer, string lifecycle)
    {
        using var installation = admin.BeginTransaction();
        Execute(admin, $"""
            REVOKE CREATE, TEMP ON DATABASE {database} FROM PUBLIC;
            REVOKE CREATE ON SCHEMA public FROM PUBLIC;
            ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            CREATE ROLE {owner} NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            ALTER DEFAULT PRIVILEGES FOR ROLE {owner} REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            CREATE SCHEMA c3a2a_acl;
            REVOKE ALL ON SCHEMA c3a2a_acl FROM PUBLIC;
            CREATE TABLE c3a2a_acl.registry (entry_id text PRIMARY KEY, sentinel text NOT NULL, enabled boolean NOT NULL);
            CREATE TABLE c3a2a_acl.evidence (actor_label text NOT NULL);
            INSERT INTO c3a2a_acl.registry VALUES ('fixture', 'placeholder only', true);
            CREATE FUNCTION c3a2a_acl.open_attempt_probe() RETURNS text
                LANGUAGE sql SECURITY INVOKER SET search_path = pg_catalog RETURN 'open';
            CREATE FUNCTION c3a2a_acl.execute_read_probe() RETURNS text
                LANGUAGE sql SECURITY INVOKER SET search_path = pg_catalog RETURN 'execute';
            CREATE FUNCTION c3a2a_acl.observe_commit_probe() RETURNS boolean
                LANGUAGE sql SECURITY INVOKER SET search_path = pg_catalog RETURN false;
            CREATE FUNCTION c3a2a_acl.hidden_probe() RETURNS text
                LANGUAGE sql SECURITY INVOKER SET search_path = pg_catalog RETURN 'internal';
            REVOKE ALL ON ALL FUNCTIONS IN SCHEMA c3a2a_acl FROM PUBLIC;
            REVOKE ALL ON ALL TABLES IN SCHEMA c3a2a_acl FROM PUBLIC;
            ALTER FUNCTION c3a2a_acl.hidden_probe() OWNER TO {owner};

            CREATE FUNCTION pg_temp.install_scram(login_name text, verifier text) RETURNS void
                LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $setup$
                BEGIN
                    EXECUTE pg_catalog.format('ALTER ROLE %I PASSWORD %L', login_name, verifier);
                END;
                $setup$;
            REVOKE ALL ON FUNCTION pg_temp.install_scram(text, text) FROM PUBLIC;
            """);

        foreach (var login in logins)
        {
            Execute(admin, $"CREATE ROLE {login.Name} LOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS");
            Scalar(admin, "SELECT pg_temp.install_scram($1, $2)", login.Name, ScramVerifier(login.Password));
        }

        Execute(admin, $"""
            DROP FUNCTION pg_temp.install_scram(text, text);
            GRANT USAGE ON SCHEMA c3a2a_acl TO {executor}, {observer}, {lifecycle}, {owner};
            GRANT EXECUTE ON FUNCTION c3a2a_acl.open_attempt_probe(), c3a2a_acl.execute_read_probe() TO {executor};
            GRANT EXECUTE ON FUNCTION c3a2a_acl.observe_commit_probe() TO {observer};
            GRANT SELECT (entry_id), UPDATE (enabled) ON c3a2a_acl.registry TO {lifecycle};
            GRANT SELECT (sentinel) ON c3a2a_acl.registry TO {owner};
            """);
        installation.Commit();
    }

    private static string ScramVerifier(string password)
    {
        const int iterations = 4096;
        var salt = RandomNumberGenerator.GetBytes(16);
        var saltedPassword = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        var clientKey = HMACSHA256.HashData(saltedPassword, "Client Key"u8);
        var storedKey = SHA256.HashData(clientKey);
        var serverKey = HMACSHA256.HashData(saltedPassword, "Server Key"u8);
        try
        {
            return FormattableString.Invariant(
                $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(storedKey)}:{Convert.ToBase64String(serverKey)}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(saltedPassword);
            CryptographicOperations.ZeroMemory(clientKey);
            CryptographicOperations.ZeroMemory(storedKey);
            CryptographicOperations.ZeroMemory(serverKey);
        }
    }

    private static NpgsqlConnection OpenLogin(string database, int port, Login login)
    {
        var settings = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = port,
            Database = database,
            Username = login.Name,
            Password = login.Password,
            Pooling = false,
            SslMode = SslMode.Disable,
            GssEncryptionMode = GssEncryptionMode.Disable,
            Options = "-c search_path=pg_catalog",
            RequireAuth = "ScramSHA256",
            IncludeErrorDetail = false,
            LogParameters = false,
            PersistSecurityInfo = false,
            Timeout = TimeoutSeconds,
            CommandTimeout = TimeoutSeconds,
            CancellationTimeout = 1000
        };
        var connection = new NpgsqlConnection(settings.ConnectionString);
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

    private static bool Rejects(NpgsqlConnection connection, string sql) =>
        RejectsAction(PermissionDenied, () => Execute(connection, sql));

    private static bool RejectsAction(string sqlState, Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (PostgresException error)
        {
            return error.SqlState == sqlState;
        }
    }

    private static int Execute(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = TimeoutSeconds };
        return command.ExecuteNonQuery();
    }

    private static object? Scalar(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = TimeoutSeconds };
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter);

        return command.ExecuteScalar();
    }

    private sealed class Login(string name)
    {
        internal string Name { get; } = name;
        internal string Password { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    }

    private const string ExactGrants = """
        WITH fixture_schema AS (
            SELECT * FROM pg_namespace WHERE nspname = 'c3a2a_acl'
        ), fixture_functions AS (
            SELECT p.* FROM pg_proc p JOIN fixture_schema n ON n.oid = p.pronamespace
        ), fixture_tables AS (
            SELECT c.* FROM pg_class c JOIN fixture_schema n ON n.oid = c.relnamespace WHERE c.relkind = 'r'
        ), actual(name, grantee, privilege, grantable, granted_by_owner) AS (
            SELECT 'schema'::text, pg_get_userbyid(a.grantee)::text, a.privilege_type, a.is_grantable, a.grantor = n.nspowner
            FROM fixture_schema n CROSS JOIN LATERAL aclexplode(coalesce(n.nspacl, acldefault('n', n.nspowner))) a
            WHERE a.grantee <> n.nspowner
            UNION ALL
            SELECT 'function:' || p.proname, pg_get_userbyid(a.grantee)::text, a.privilege_type, a.is_grantable, a.grantor = p.proowner
            FROM fixture_functions p CROSS JOIN LATERAL aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
            WHERE a.grantee <> p.proowner
            UNION ALL
            SELECT 'table:' || c.relname, pg_get_userbyid(a.grantee)::text, a.privilege_type, a.is_grantable, a.grantor = c.relowner
            FROM fixture_tables c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) a
            WHERE a.grantee <> c.relowner
            UNION ALL
            SELECT 'column:' || c.relname || '.' || col.attname, pg_get_userbyid(a.grantee)::text,
                a.privilege_type, a.is_grantable, a.grantor = c.relowner
            FROM fixture_tables c JOIN pg_attribute col ON col.attrelid = c.oid
            CROSS JOIN LATERAL aclexplode(col.attacl) a WHERE a.grantee <> c.relowner
        ), expected(name, grantee, privilege, grantable, granted_by_owner) AS (
            VALUES ('schema', $1, 'USAGE', false, true), ('schema', $2, 'USAGE', false, true),
                ('schema', $3, 'USAGE', false, true), ('schema', $4, 'USAGE', false, true),
                ('function:open_attempt_probe', $1, 'EXECUTE', false, true),
                ('function:execute_read_probe', $1, 'EXECUTE', false, true),
                ('function:observe_commit_probe', $2, 'EXECUTE', false, true),
                ('column:registry.entry_id', $3, 'SELECT', false, true),
                ('column:registry.enabled', $3, 'UPDATE', false, true),
                ('column:registry.sentinel', $4, 'SELECT', false, true)
        ), differences AS (
            (SELECT * FROM actual EXCEPT ALL SELECT * FROM expected)
            UNION ALL
            (SELECT * FROM expected EXCEPT ALL SELECT * FROM actual)
        )
        SELECT NOT EXISTS (SELECT 1 FROM differences)
            AND (SELECT count(*) FROM fixture_functions) = 4
            AND (SELECT count(*) FROM fixture_tables) = 2
            AND NOT EXISTS (SELECT 1 FROM fixture_functions WHERE prosecdef OR pronargs <> 0
                OR proconfig IS DISTINCT FROM ARRAY['search_path=pg_catalog']
                OR pg_get_userbyid(proowner)::text <> CASE WHEN proname = 'hidden_probe' THEN $4 ELSE current_user::text END)
            AND EXISTS (SELECT 1 FROM pg_default_acl d WHERE d.defaclrole = current_user::regrole
                AND d.defaclnamespace = 0 AND d.defaclobjtype = 'f'
                AND NOT EXISTS (SELECT 1 FROM aclexplode(d.defaclacl) a WHERE a.grantee = 0))
        """;
}
