using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using Npgsql;

namespace PostgresNativeVerifier;

internal sealed record ProofAttempt(InventoryProofEnvelope Fields, byte[] Payload);

internal sealed class VerifierFixture(ScratchCluster cluster, ScratchCredentials credentials) : IDisposable
{
    internal const string Executor = "c3a2b_executor";
    internal const string History = "c3a2b_history";
    internal const string Lifecycle = "c3a2b_lifecycle";
    internal const string Observer = "c3a2b_observer";
    internal const string General = "c3a2b_general";
    internal const string Owner = "c3a2b_owner";
    private static readonly Guid CurrentTerminal = new("f4c436a9-1af8-41e2-a43f-7224ebc94e04");
    private static readonly Guid CurrentOrganization = new("ab7288bc-3bb1-455d-b949-3c18d66f2923");
    private static readonly Guid CurrentAssociation = new("fdd7febe-ce42-4c3f-8ebc-2e2102da9704");
    private static readonly Guid HistoryTerminal = new("8c884023-0d3a-4c1b-a99e-574fae50eae3");
    private static readonly InventoryProofScope CurrentScope = new(CurrentTerminal, CurrentOrganization, CurrentAssociation);
    private static readonly InventoryProofScope HistoryScope = new(HistoryTerminal);

    internal NpgsqlConnection Admin { get; } = cluster.BootstrapConnection();
    internal ScratchKey? ActiveKey { get; set; }
    internal static InventoryProofScope CustomerScope => CurrentScope;

    internal void Install(ScratchKey initialKey)
    {
        var nativePath = cluster.Native.Replace('\\', '/').Replace("'", "''", StringComparison.Ordinal);
        using var transaction = Admin.BeginTransaction();
        credentials.InstallLogins(Admin, transaction);
        Execute(Admin, $"""
            CREATE SCHEMA c3a2b_native;
            REVOKE ALL ON SCHEMA c3a2b_native FROM PUBLIC;
            CREATE FUNCTION c3a2b_native.equal_tag(bytea, bytea) RETURNS boolean
                AS '{nativePath}', 'c3a2b_equal_tag'
                LANGUAGE C IMMUTABLE PARALLEL SAFE CALLED ON NULL INPUT;
            REVOKE EXECUTE ON FUNCTION c3a2b_native.equal_tag(bytea, bytea) FROM PUBLIC;
            CREATE SCHEMA c3a2b_crypto;
            REVOKE ALL ON SCHEMA c3a2b_crypto FROM PUBLIC;
            CREATE EXTENSION pgcrypto WITH SCHEMA c3a2b_crypto;
            REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA c3a2b_crypto FROM PUBLIC;
            """, transaction);
        Execute(Admin, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Verifier.sql")), transaction);
        InsertActor(Executor, CurrentScope, transaction);
        InsertActor(History, HistoryScope, transaction);
        AddKey(initialKey, transaction);
        Execute(Admin, """
            INSERT INTO c3a2b_private.domain(singleton, audience, epoch, key_id, fenced, server_port, postmaster_started)
            VALUES (true, $1, $2, $3, false, pg_catalog.inet_server_port(), pg_catalog.pg_postmaster_start_time())
            """, transaction, initialKey.Audience, initialKey.Epoch, initialKey.Id);
        transaction.Commit();
        ActiveKey = initialKey;
    }

    internal void VerifyRuntimeModules()
    {
        Checks.Require(Equals(false, Scalar(Admin, "SELECT c3a2b_native.equal_tag(NULL::bytea, NULL::bytea)")),
            "Loaded comparator did not reject null input.");
        using var backend = Process.GetProcessById(Admin.ProcessID);
        var modules = backend.Modules.Cast<ProcessModule>().ToArray();
        Checks.Require(modules.Any(module => ScratchCluster.SamePath(module.FileName, cluster.Native)),
            "The PostgreSQL backend did not load the scratch comparator DLL.");
        Checks.Require(modules.Any(module => ScratchCluster.SamePath(module.FileName, cluster.CryptoRuntime)),
            "The PostgreSQL backend did not bind the selected distribution's libcrypto DLL.");
    }

    internal void AddKey(ScratchKey key, NpgsqlTransaction? transaction = null) =>
        Execute(Admin, """
            INSERT INTO c3a2b_private.keys(key_id, audience, epoch, key_bytes, status, not_before, expires_at)
            VALUES ($1, $2, $3, $4, 'active', pg_catalog.clock_timestamp() - interval '1 minute',
                pg_catalog.clock_timestamp() + interval '1 hour')
            """, transaction, key.Id, key.Audience, key.Epoch, key.Bytes);

    private void InsertActor(string role, InventoryProofScope scope, NpgsqlTransaction transaction) =>
        Execute(Admin, """
            INSERT INTO c3a2b_private.actor_sessions(login_role, executor_id, account_id, session_id, terminal_id,
                organization_id, association_id, active, expires_at)
            VALUES ($1::name, $2, $3, $4, $5::uuid, $6::uuid, $7::uuid, true, pg_catalog.clock_timestamp() + interval '1 hour')
            """, transaction, role, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), scope.TerminalId,
            scope.OrganizationId is { } organization ? organization : DBNull.Value,
            scope.AssociationId is { } association ? association : DBNull.Value);

    internal bool IsReady()
    {
        using var observer = Open(Observer);
        return Equals(true, Scalar(observer, "SELECT c3a2b_api.is_ready()"));
    }

    internal bool Activate(ScratchKey key)
    {
        using var lifecycle = Open(Lifecycle);
        var accepted = Equals(true, Scalar(lifecycle, "SELECT c3a2b_api.activate($1, $2)", null, key.Epoch, key.Id));
        if (accepted)
            ActiveKey = key;
        return accepted;
    }

    internal bool Fence()
    {
        using var lifecycle = Open(Lifecycle);
        return Equals(true, Scalar(lifecycle, "SELECT c3a2b_api.fence()"));
    }

    internal NpgsqlConnection Open(string role = Executor) =>
        ScratchCluster.Open(cluster.ConnectionSettings(cluster.Database, role, credentials.Password(role)));

    internal NpgsqlDataSource Pool(string role = Executor)
    {
        var target = cluster.ConnectionSettings(cluster.Database, role, credentials.Password(role));
        target.Pooling = true;
        target.MaxPoolSize = 1;
        target.NoResetOnClose = false;
        target.Multiplexing = false;
        return NpgsqlDataSource.Create(target.ConnectionString);
    }

    internal ProofAttempt? Challenge(NpgsqlConnection connection, NpgsqlTransaction transaction,
        InventoryProofOperationCode operation = InventoryProofOperationCode.CustomerCurrent,
        InventoryReadKind kind = InventoryReadKind.List, byte[]? payload = null)
    {
        Checks.Require(connection.Host == "127.0.0.1" && connection.Port == cluster.Port && connection.Database == cluster.Database,
            "Challenge connection differs from the attested scratch target.");
        var descriptor = InventoryProofOperation.Read(operation);
        payload ??= DefaultPayload(descriptor, kind);
        using var command = Command(connection, "SELECT * FROM c3a2b_api.open_challenge($1, $2, $3)",
            transaction, (short)operation, (short)kind, payload);
        using var row = command.ExecuteReader();
        if (!row.Read())
            return null;
        var attempt = ReadCurrentChallenge(row, descriptor, kind, payload);
        Checks.Require(!row.Read(), "The challenge returned more than one row.");
        return attempt;
    }

    internal static ProofAttempt ReadCurrentChallenge(NpgsqlDataReader row, InventoryProofOperation descriptor,
        InventoryReadKind kind, byte[] payload)
    {
        var domain = new InventoryProofDomain(row.GetGuid(0), row.GetGuid(1), row.GetGuid(2), row.GetGuid(3));
        var issued = DateTimeOffset.UnixEpoch.AddTicks(checked(row.GetInt64(7) * 10));
        var challenge = new InventoryProofChallenge(checked((uint)row.GetInt32(4)),
            ulong.Parse(row.GetString(5), CultureInfo.InvariantCulture), row.GetInt64(6), issued, issued.AddSeconds(5));
        var scope = new InventoryProofScope(row.GetGuid(10),
            row.IsDBNull(11) ? null : row.GetGuid(11), row.IsDBNull(12) ? null : row.GetGuid(12));
        var fields = new InventoryProofEnvelope(domain, challenge, row.GetGuid(8), row.GetGuid(9),
            A2ValidationProfile.HttpsMegaSession, descriptor, kind, scope, [.. SHA256.HashData(payload)]);
        return new ProofAttempt(fields, payload);
    }

    internal byte[] Seal(ProofAttempt attempt) => SealBody(InventoryProofEnvelopeCodec.EncodeBody(attempt.Fields));

    internal byte[] SealBody(byte[] body, byte[]? alternateKey = null)
    {
        var key = alternateKey ?? ActiveKey?.Bytes ?? throw new TestFailure("The scratch signer has no active key.");
        return [.. body, .. HMACSHA256.HashData(key, body)];
    }

    internal static bool Verify(NpgsqlConnection connection, NpgsqlTransaction transaction, byte[] proof, byte[] payload) =>
        Equals(true, Scalar(connection, "SELECT c3a2b_api.verify_and_consume($1, $2)", transaction, proof, payload));

    internal static object? Scalar(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null,
        params object[] parameters)
    {
        using var command = Command(connection, sql, transaction, parameters);
        return command.ExecuteScalar();
    }

    internal static int Execute(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null,
        params object[] parameters)
    {
        using var command = Command(connection, sql, transaction, parameters);
        return command.ExecuteNonQuery();
    }

    internal static NpgsqlCommand Command(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction,
        params object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            if (parameter is DBNull)
                command.Parameters.Add(new NpgsqlParameter<Guid?> { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid, TypedValue = null });
            else
                command.Parameters.AddWithValue(parameter);
        }
        return command;
    }

    public void Dispose() => Admin.Dispose();

    private static byte[] DefaultPayload(InventoryProofOperation descriptor, InventoryReadKind kind)
    {
        var scope = descriptor.AccountKind == MegaMaintenance.Domain.Identity.AccountKind.Customer ? CurrentScope : HistoryScope;
        var historical = descriptor.AccessMode == MegaMaintenance.Domain.Authorization.AuthorityAccessMode.Historical;
        var request = new InventoryProofRequest(new InventoryFilter(TerminalId: scope.TerminalId, Search: "é"),
            historical ? new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1_234_560) : null);
        return InventoryProofPayloadCodec.Encode(request, descriptor, kind, scope);
    }
}
