using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class ProtectedAuthorizationLockSpikeStore(AuthorityTestStore authority) : IAsyncDisposable
{
    internal const string LockColumn = "c1d_spike_lock_only";
    internal const string Guard = "c1d_spike_reject_lock_update";
    internal const string GuardMessage = "Spike-only lock column cannot be updated.";

    internal static readonly LockTarget[] Targets =
    [
        new("public", "AspNetUsers", ["Id", "IsActive"]),
        new("public", "UserSessions", ["Id", "UserId", "RevokedAtUtc", "IdleExpiresAtUtc", "AbsoluteExpiresAtUtc"]),
        new("maintenance", "AccountOrganizationMemberships", ["AccountId", "OrganizationId", "RevokedAtUtc"]),
        new("maintenance", "OrganizationTerminalAssociations", ["Id", "OrganizationId", "TerminalId", "ValidFromUtc", "ValidUntilUtc"]),
        new("maintenance", "AccountTerminalGrants", ["Id", "AccountId", "TerminalId", "RevokedAtUtc"]),
        new("maintenance", "AccountPermissionGrants", ["Id", "TerminalGrantId", "SourcePermissionGrantId", "RevokedAtUtc"]),
        new("maintenance", "TerminalLocationHistoryHeads", ["TerminalId", "LastTreeVersion"]),
        new("maintenance", "FunctionalPositions", ["Id", "TerminalId"])
    ];

    internal AuthorityTestStore Authority { get; } = authority;
    internal string Role { get; } = "mega_c1d_spike_read_" + Guid.NewGuid().ToString("N");
    internal Guid Account => Authority.Records.Session.User.Id;
    internal Guid Session => Authority.Records.Session.SessionId;
    internal Guid Association { get; private set; }

    internal static async Task<ProtectedAuthorizationLockSpikeStore> CreateAsync(string connectionString)
    {
        var store = new ProtectedAuthorizationLockSpikeStore(
            await AuthorityTestStore.CreateAsync(connectionString, identityFirst: true));
        try
        {
            await using (var admin = await store.Authority.OpenAdminAsync())
            await using (var ddl = await admin.BeginTransactionAsync())
            {
                Assert.Equal(18, admin.PostgreSqlVersion.Major);
                Assert.StartsWith("mega_history_", admin.Database, StringComparison.Ordinal);
                Assert.EndsWith("_tests", admin.Database, StringComparison.Ordinal);
                await store.InstallSpikeDdlAsync(admin);
                await ddl.CommitAsync();
            }

            await using var writer = await store.Authority.OpenAsync();
            await using var seed = await writer.BeginTransactionAsync();
            await store.Authority.BeginWriterAsync(writer);
            await AuthorityTestStore.MembershipAsync(writer, store.Account, store.Authority.OrganizationId);
            store.Association = await store.Authority.AssociationAsync(writer);
            await seed.CommitAsync();
            return store;
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    private async Task InstallSpikeDdlAsync(NpgsqlConnection admin)
    {
        // Spike-only DDL on a fresh opt-in synthetic DB. Existing guards, functions, and ACLs remain in place.
        await HistoryTestSupport.ExecuteAsync(admin, $$"""
            CREATE ROLE {{Role}} NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
            GRANT USAGE ON SCHEMA public,maintenance TO {{Role}};
            ALTER DEFAULT PRIVILEGES FOR ROLE {{Role}} REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;

            CREATE FUNCTION maintenance.{{Guard}}() RETURNS trigger
                LANGUAGE plpgsql SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
            BEGIN
                RAISE EXCEPTION '{{GuardMessage}}' USING ERRCODE='23514';
            END;
            $guard$;
            REVOKE ALL ON FUNCTION maintenance.{{Guard}}() FROM PUBLIC;
            """);

        foreach (var target in Targets)
            await HistoryTestSupport.ExecuteAsync(admin, $$"""
                ALTER TABLE {{target.QualifiedName}} ADD COLUMN {{LockColumn}} boolean NOT NULL DEFAULT false;
                CREATE TRIGGER {{Guard}} BEFORE UPDATE OF {{LockColumn}} ON {{target.QualifiedName}}
                    FOR EACH STATEMENT EXECUTE FUNCTION maintenance.{{Guard}}();
                ALTER TABLE {{target.QualifiedName}} ENABLE ALWAYS TRIGGER {{Guard}};
                GRANT SELECT ({{target.QuotedReadColumns}}),
                    UPDATE ({{LockColumn}}) ON {{target.QualifiedName}} TO {{Role}};
                """);
    }

    internal async Task<NpgsqlConnection> OpenReadOwnerAsync()
    {
        var connection = await Authority.OpenAdminAsync();
        try
        {
            // An administrator enters the NOLOGIN role on an unpooled test connection. SET SESSION
            // AUTHORIZATION also changes session_user, so SET ROLE checks use the restricted identity.
            await HistoryTestSupport.ExecuteAsync(connection, "SET SESSION AUTHORIZATION " + Role);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    internal async Task<bool> HasLiveScopeRowsAsync(NpgsqlConnection reader)
    {
        // Spike-only presence/freshness checks for the real rows in C1 section 14.2 order.
        // A2 signer/session evidence, business proof and grant/source-chain decisions are separate.
        return await ReadAsync(reader, """
            SELECT "Id" FROM public."AspNetUsers" WHERE "Id"=$1 AND "IsActive" FOR SHARE
            """, Account) is Guid
            && await ReadAsync(reader, """
            SELECT "Id" FROM public."UserSessions" WHERE "Id"=$1 AND "UserId"=$2 AND "RevokedAtUtc" IS NULL
                AND "IdleExpiresAtUtc">statement_timestamp() AND "AbsoluteExpiresAtUtc">statement_timestamp() FOR SHARE
            """, Session, Account) is Guid
            && await ReadAsync(reader, """
            SELECT "AccountId" FROM maintenance."AccountOrganizationMemberships"
            WHERE "AccountId"=$1 AND "OrganizationId"=$2 AND "RevokedAtUtc" IS NULL FOR SHARE
            """, Account, Authority.OrganizationId) is Guid
            && await ReadAsync(reader, """
            SELECT "Id" FROM maintenance."OrganizationTerminalAssociations"
            WHERE "Id"=$1 AND "OrganizationId"=$2 AND "TerminalId"=$3 AND "ValidFromUtc"<=statement_timestamp()
                AND ("ValidUntilUtc" IS NULL OR "ValidUntilUtc">statement_timestamp()) FOR SHARE
            """, Association, Authority.OrganizationId, Authority.TerminalId) is Guid;
    }

    internal Task<int> CloseScopeAsync(NpgsqlConnection writer, bool membership) =>
        membership
            ? ExecuteAsync(writer, """
                UPDATE maintenance."AccountOrganizationMemberships" SET "RevokedAtUtc"=statement_timestamp()
                WHERE "AccountId"=$1
                """, Account)
            : ExecuteAsync(writer, """
                UPDATE maintenance."OrganizationTerminalAssociations" SET "ValidUntilUtc"=statement_timestamp()
                WHERE "Id"=$1
                """, Association);

    internal static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] values)
    {
        var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 12 };
        foreach (var value in values)
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        return command;
    }

    internal static async Task<object?> ReadAsync(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return await command.ExecuteScalarAsync();
    }

    internal static async Task<int> ExecuteAsync(NpgsqlConnection connection, string sql, params object[] values)
    {
        await using var command = Command(connection, sql, values);
        return await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using var admin = await Authority.OpenAdminAsync();
            if (await ReadAsync(admin, "SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=$1)", Role) is true)
            {
                await using var cleanup = await admin.BeginTransactionAsync();
                foreach (var target in Targets)
                    await HistoryTestSupport.ExecuteAsync(admin, $$"""
                        REVOKE SELECT ({{target.QuotedReadColumns}}),
                            UPDATE ({{LockColumn}}) ON {{target.QualifiedName}} FROM {{Role}};
                        """);
                await HistoryTestSupport.ExecuteAsync(admin, $"""
                    ALTER DEFAULT PRIVILEGES FOR ROLE {Role} GRANT EXECUTE ON FUNCTIONS TO PUBLIC;
                    REVOKE USAGE ON SCHEMA public,maintenance FROM {Role};
                    DROP ROLE {Role};
                    """);
                await cleanup.CommitAsync();
            }
        }
        finally
        {
            await Authority.DisposeAsync();
        }
    }

    internal sealed record LockTarget(string Schema, string Table, string[] ReadColumns)
    {
        internal string QualifiedName => $"{Schema}.\"{Table}\"";
        internal string QuotedReadColumns => string.Join(", ", ReadColumns.Select(column => $"\"{column}\""));
    }
}
