using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Principal;
using Npgsql;

namespace PostgresNativeVerifier;

internal sealed class ScratchCluster
{
    internal const string Bootstrap = "c3a2b_bootstrap";
    private const int ControlTimeoutSeconds = 180;
    private readonly string bin;
    private readonly string runDirectory;
    private readonly string password;
    private readonly Guid runId;

    internal ScratchCluster(string bin, string runDirectory, Guid runId, int port, string password, bool clone = false)
    {
        this.bin = Path.GetFullPath(bin);
        this.runDirectory = Path.GetFullPath(runDirectory);
        this.runId = runId;
        this.password = password;
        Checks.Require(Path.GetFileName(this.runDirectory) == $"c1-c3a2b-{runId:N}"
            && Directory.GetParent(this.runDirectory)?.Name == "artifacts" && File.Exists(Path.Combine(this.bin, "pg_ctl.exe")),
            "Invalid isolated PostgreSQL run path.");
        VerifyDirectory(this.runDirectory);
        DirectoryPath = clone ? Path.Combine(this.runDirectory, "clone") : this.runDirectory;
        Port = port;
    }

    internal string Database => $"c3a2b_{runId:N}";
    internal string DirectoryPath { get; }
    internal string Data => Path.Combine(DirectoryPath, "data");
    internal string Log => Path.Combine(DirectoryPath, "postgres.log");
    internal string Native => Path.Combine(runDirectory, "native", "mega_c3a2b_compare.dll");
    internal string CryptoRuntime => Path.Combine(bin, "libcrypto-3-x64.dll");
    internal int Port { get; }

    internal NpgsqlConnection BootstrapConnection(bool defaultDatabase = false)
    {
        AssertProcess();
        var target = ConnectionSettings(defaultDatabase ? "postgres" : Database, Bootstrap, password);
        var connection = Open(target);
        try
        {
            AssertCluster(connection);
            if (!defaultDatabase)
                Checks.Require(Equals($"c3a2b-synthetic-{runId:N}", VerifierFixture.Scalar(connection, """
                    SELECT pg_catalog.shobj_description(oid, 'pg_database')
                    FROM pg_catalog.pg_database WHERE datname = pg_catalog.current_database()
                    """)), "Disposable database marker did not match this run.");
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    internal NpgsqlConnectionStringBuilder ConnectionSettings(string database, string role, string rolePassword) =>
        new()
        {
            Host = "127.0.0.1",
            Port = Port,
            Database = database,
            Username = role,
            Password = rolePassword,
            RequireAuth = "ScramSHA256",
            Options = "-c search_path=pg_catalog",
            Pooling = false,
            SslMode = SslMode.Disable,
            GssEncryptionMode = GssEncryptionMode.Disable,
            Timeout = 5,
            CommandTimeout = 15,
            CancellationTimeout = 2000,
            LogParameters = false,
            IncludeErrorDetail = false
        };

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

    internal void CreateDatabase()
    {
        using var bootstrap = BootstrapConnection(defaultDatabase: true);
        VerifierFixture.Execute(bootstrap, $"CREATE DATABASE {Database} TEMPLATE template0");
        VerifierFixture.Execute(bootstrap, $"COMMENT ON DATABASE {Database} IS 'c3a2b-synthetic-{runId:N}'");
        VerifierFixture.Execute(bootstrap, $"REVOKE CREATE, TEMP ON DATABASE {Database} FROM PUBLIC");
    }

    internal ScratchCluster ColdClone()
    {
        Checks.Require(!File.Exists(Path.Combine(Data, "postmaster.pid")), "Source must stop before the cold clone.");
        using var portReservation = new TcpListener(IPAddress.Loopback, 0);
        portReservation.Start();
        var clonePort = ((IPEndPoint)portReservation.LocalEndpoint).Port;
        Checks.Require(clonePort != Port, "Cold clone must have an independent port.");
        var clone = new ScratchCluster(bin, runDirectory, runId, clonePort, password, clone: true);
        Checks.Require(!Directory.Exists(clone.DirectoryPath), "Cold clone destination already exists.");
        CopyClosedDirectory(Data, clone.Data);
        File.AppendAllText(Path.Combine(clone.Data, "postgresql.conf"),
            FormattableString.Invariant($"\nport={clone.Port}\n"));
        portReservation.Stop();
        return clone;
    }

    internal void Stop()
    {
        AssertProcess();
        Control("-m", "fast", "-w", "stop");
        Checks.Require(!File.Exists(Path.Combine(Data, "postmaster.pid")), "Scratch PostgreSQL PID remained after shutdown.");
    }

    internal void Start()
    {
        VerifyDirectory(DirectoryPath);
        VerifyDirectory(Data);
        Checks.Require(!File.Exists(Path.Combine(Data, "postmaster.pid")), "Scratch cluster is already marked running.");
        Control("-l", Log, "-w", "start");
        AssertProcess();
    }

    private void Control(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(bin, "pg_ctl.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in new[] { "-D", Data, "-t", ControlTimeoutSeconds.ToString(CultureInfo.InvariantCulture) }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new TestFailure("Could not launch scratch PostgreSQL control.");
        Checks.Require(process.WaitForExit((ControlTimeoutSeconds + 5) * 1000) && process.ExitCode == 0,
            "Scratch PostgreSQL control failed.");
    }

    private void AssertProcess()
    {
        VerifyRestrictedDirectory(DirectoryPath);
        VerifyRestrictedDirectory(Data);
        var fields = File.ReadAllLines(Path.Combine(Data, "postmaster.pid"));
        var pid = fields.Length >= 4 ? int.Parse(fields[0], CultureInfo.InvariantCulture) : -1;
        Checks.Require(pid > 0 && SamePath(fields[1], Data) && fields[3] == Port.ToString(CultureInfo.InvariantCulture),
            "Unexpected scratch PostgreSQL PID file identity.");
        using var process = Process.GetProcessById(pid);
        var started = DateTimeOffset.FromUnixTimeSeconds(long.Parse(fields[2], CultureInfo.InvariantCulture));
        Checks.Require(!process.HasExited && SamePath(process.MainModule?.FileName ?? string.Empty, Path.Combine(bin, "postgres.exe"))
            && (process.StartTime.ToUniversalTime() - started).Duration() < TimeSpan.FromSeconds(10),
            "Scratch PostgreSQL executable or process start identity did not match.");
    }

    private void AssertCluster(NpgsqlConnection connection)
    {
        using var command = VerifierFixture.Command(connection, """
            SELECT pg_catalog.current_setting('data_directory'),
                pg_catalog.inet_server_addr() = inet '127.0.0.1'
                AND pg_catalog.inet_client_addr() = inet '127.0.0.1'
                AND pg_catalog.inet_server_port() = $1
                AND NOT pg_catalog.pg_is_in_recovery()
                AND session_user = 'c3a2b_bootstrap'
                AND pg_catalog.current_setting('server_version_num') = '180007'
                AND pg_catalog.current_setting('server_encoding') = 'UTF8'
                AND pg_catalog.current_setting('listen_addresses') = '127.0.0.1'
                AND pg_catalog.current_setting('password_encryption') = 'scram-sha-256'
                AND EXISTS (
                    SELECT FROM pg_catalog.pg_hba_file_rules WHERE type = 'host' AND address = '127.0.0.1'
                      AND auth_method = 'scram-sha-256' AND error IS NULL)
                AND NOT EXISTS (
                    SELECT FROM pg_catalog.pg_hba_file_rules WHERE error IS NOT NULL OR auth_method <> 'scram-sha-256'),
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
            """, null, Port);
        using var row = command.ExecuteReader();
        Checks.Require(row.Read() && row.GetBoolean(1) && SamePath(row.GetString(0), Data),
            "Server is not the expected PostgreSQL 18.7 SCRAM loopback cluster.");
        Checks.Require(row.GetBoolean(2), "Scratch PostgreSQL logging controls did not match.");
    }

    private static void CopyClosedDirectory(string source, string destination)
    {
        VerifyDirectory(source);
        Directory.CreateDirectory(destination);
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            Checks.Require(!entry.Attributes.HasFlag(FileAttributes.ReparsePoint), "Unexpected link in cold clone source.");
            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo)
                CopyClosedDirectory(entry.FullName, target);
            else
                File.Copy(entry.FullName, target);
        }
    }

    private static void VerifyDirectory(string path) =>
        Checks.Require(Directory.Exists(path) && !File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint),
            "Scratch directory is absent or redirected.");

    private static void VerifyRestrictedDirectory(string path)
    {
        VerifyDirectory(path);
        if (!OperatingSystem.IsWindows())
            throw new TestFailure("The scratch harness requires the Windows directory ACL checks.");
        using var identity = WindowsIdentity.GetCurrent();
        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var rules = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Access)
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        Checks.Require(rules.Length != 0, "Scratch data directory has no approved Windows access.");
        foreach (var rule in rules)
            Checks.Require(rule.AccessControlType == AccessControlType.Allow
                && (rule.IdentityReference.Equals(identity.User) || rule.IdentityReference.Equals(system)),
                "Scratch data directory has unexpected Windows access.");
    }

    internal static bool SamePath(string first, string second) => first.Length > 0 && second.Length > 0
        && Path.GetFullPath(first).Equals(Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
}
