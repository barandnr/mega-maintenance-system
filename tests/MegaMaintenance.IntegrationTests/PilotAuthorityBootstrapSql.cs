using System.Text.RegularExpressions;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

// This installer receives a database created by this fixture. Application configuration never calls it.
internal sealed class PilotAuthorityBootstrapSql : IAsyncDisposable
{
    private const string WriteGuardDefinitionSql = "SELECT pg_get_functiondef('maintenance.authority_write_guard()'::regprocedure)";

    private readonly AuthorityTestStore store;
    private readonly string databaseName;
    private readonly string clusterId;
    private readonly string serverEndpoint;
    private readonly HashSet<string> existingDatabases;
    private readonly string executor = "mega_step5a_" + Guid.NewGuid().ToString("N");
    private readonly string password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

    private PilotAuthorityBootstrapSql(AuthorityTestStore store, string clusterId, string serverEndpoint, HashSet<string> existingDatabases,
        SessionUser pilotOperator, SessionUser target)
    {
        this.store = store;
        this.clusterId = clusterId;
        this.serverEndpoint = serverEndpoint;
        this.existingDatabases = existingDatabases;
        databaseName = new NpgsqlConnectionStringBuilder(store.ConnectionString).Database!;
        Operator = pilotOperator;
        Target = target;
    }

    internal string ConnectionString => store.ConnectionString;
    internal string ExecutorConnection => new NpgsqlConnectionStringBuilder(ConnectionString)
    {
        Username = executor,
        Password = password,
        Pooling = false
    }.ConnectionString;

    internal SessionUser Operator { get; }
    internal SessionUser Target { get; }
    internal Guid TerminalId => store.TerminalId;
    internal Guid LocationId => store.Records.Installations.LocationId;
    internal Guid OtherTerminalId => store.Records.Installations.OtherTerminalId;
    internal Guid OtherLocationId => store.Records.Installations.OtherLocationId;
    internal Guid TerminalGrantId { get; } = Guid.NewGuid();
    internal Guid PermissionId { get; } = Guid.NewGuid();

    internal Task<NpgsqlConnection> OpenAdminAsync() => store.OpenAdminAsync();

    internal static async Task<PilotAuthorityBootstrapSql> CreateAsync(IdentityDatabaseFixture fixture, TimeSpan? validity = null)
    {
        var validatedConnection = fixture.ConnectionString;
        ValidateSource(validatedConnection);
        await using var cluster = new NpgsqlConnection(HistoryTestEnvironment.AdminConnectionString);
        await cluster.OpenAsync();
        var clusterId = (string)(await ScalarAsync(cluster, "SELECT system_identifier::text FROM pg_control_system()"))!;
        var serverEndpoint = Assert.IsType<string>(await ScalarAsync(cluster,
            "SELECT host(inet_server_addr()) || '/' || inet_server_port()"));
        var existing = new HashSet<string>((string[])(await ScalarAsync(cluster, "SELECT array_agg(datname::text) FROM pg_database"))!,
            StringComparer.Ordinal);
        var store = await AuthorityTestStore.CreateAsync(validatedConnection, identityFirst: true, seedRecords: false);
        try
        {
            var factory = store.Records.Factory;
            var pilotOperator = await SessionTestAccounts.CreateAsync(factory.Services, kind: AccountKind.MegaPersonnel);
            var target = await SessionTestAccounts.CreateAsync(factory.Services, kind: AccountKind.MegaPersonnel);
            var pilot = new PilotAuthorityBootstrapSql(store, clusterId, serverEndpoint, existing, pilotOperator, target);
            await using var installer = await store.OpenAdminAsync();
            await pilot.InstallAsync(installer, validity ?? TimeSpan.FromMinutes(10));
            return pilot;
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    private static void ValidateSource(string source)
    {
        var migration = new NpgsqlConnectionStringBuilder(source);
        var admin = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString);
        if ((migration.Host, migration.Port, migration.Database) != (admin.Host, admin.Port, admin.Database)
            || migration.Username != "mega_tests" || admin.Username != "mega_history_test_admin"
            || admin.Host is not ("localhost" or "127.0.0.1" or "::1")
            || admin.Database?.EndsWith("_tests", StringComparison.Ordinal) != true)
            throw new InvalidOperationException("The pilot source does not match the isolated test fixture.");
    }

    private async Task InstallAsync(NpgsqlConnection connection, TimeSpan validity)
    {
        // Fail before any pilot DDL. A loopback address, name suffix or environment flag alone is insufficient.
        if (connection.Database != databaseName || existingDatabases.Contains(connection.Database)
            || !Regex.IsMatch(databaseName, @"\Amega_history_[a-f0-9]{32}_tests\z")
            || !string.Equals(clusterId, await ScalarAsync(connection, "SELECT system_identifier::text FROM pg_control_system()") as string,
                StringComparison.Ordinal))
            throw new InvalidOperationException("The pilot requires its freshly allocated test database.");
        // The client connects through loopback. A published container port can use a different server-side interface.
        if (!Equals(true, await ScalarAsync(connection, """
            SELECT NOT pg_is_in_recovery()
                AND session_user='mega_history_test_admin'
                AND (host(inet_server_addr()) || '/' || inet_server_port())=$1
                AND to_regprocedure('maintenance.authority_write_guard()') IS NOT NULL
                AND to_regprocedure('maintenance.authority_require_complete()') IS NOT NULL
                AND to_regnamespace('step5a_pilot') IS NULL
            """, null, serverEndpoint)))
            throw new InvalidOperationException("The fresh test database has an unexpected C1-A installation.");

        await using var transaction = await connection.BeginTransactionAsync();
        var guard = (string)(await ScalarAsync(connection, WriteGuardDefinitionSql, transaction))!;
        var liveness = (string)(await ScalarAsync(connection,
            "SELECT pg_get_functiondef('maintenance.authority_permission_live(uuid)'::regprocedure)", transaction))!;
        await ExecuteAsync(connection, ApprovalSql, transaction);
        await ExecuteAsync(connection, """
            INSERT INTO step5a_pilot.approval (operator_id,target_id,terminal_id,location_id,terminal_grant_id,permission_id,ends)
            VALUES ($1,$2,$3,$4,$5,$6,clock_timestamp() + $7)
            """, transaction, Operator.Id, Target.Id, TerminalId, LocationId, TerminalGrantId, PermissionId, validity);
        using var names = new NpgsqlCommandBuilder();
        var role = names.QuoteIdentifier(executor);
        // The only interpolated literal is generated uppercase hexadecimal. It is never written to test output.
        await ExecuteAsync(connection, $"""
            CREATE ROLE {role} LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS PASSWORD '{password}';
            GRANT USAGE ON SCHEMA step5a_pilot,maintenance TO {role};
            GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid),maintenance.record_audit_assert_actor()
                TO {role};
            """, transaction);
        var updatedGuard = ReplaceOnce(guard, TerminalAnchor, TerminalRoot);
        updatedGuard = ReplaceOnce(updatedGuard, PermissionAnchor, PermissionRoot);
        updatedGuard = ReplaceOnce(updatedGuard, RevocationAnchor, RevocationCheck);
        await ExecuteAsync(connection, updatedGuard, transaction);
        await ExecuteAsync(connection, ReplaceOnce(liveness, LiveAnchor, LiveCheck), transaction);
        await ExecuteAsync(connection, FunctionsSql, transaction);
        await ExecuteAsync(connection, $"""
            GRANT EXECUTE ON FUNCTION step5a_pilot.grant_create(uuid,uuid,uuid,text),step5a_pilot.revoke_grant() TO {role};
            """, transaction);
        await transaction.CommitAsync();
    }

    private static string ReplaceOnce(string definition, string anchor, string replacement)
    {
        var pattern = string.Join(@"\r?\n[ \t]*", anchor.Split('\n').Select(line => Regex.Escape(line.Trim())));
        var matches = Regex.Matches(definition, pattern);
        if (matches.Count != 1)
            throw new InvalidOperationException("The installed C1-A SQL differs from the pilot's expected function.");
        var match = matches[0];
        return definition[..match.Index] + replacement + definition[(match.Index + match.Length)..];
    }

    internal async Task AssertInvalidInstallationsRejectedAsync(string originalConnection)
    {
        var wrongSource = new NpgsqlConnectionStringBuilder(originalConnection) { Database = databaseName };
        Assert.Throws<InvalidOperationException>(() => ValidateSource(wrongSource.ConnectionString));
        var settings = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.AdminConnectionString)
        {
            Database = new NpgsqlConnectionStringBuilder(originalConnection).Database,
            Pooling = false
        };
        await using var wrong = new NpgsqlConnection(settings.ConnectionString);
        await wrong.OpenAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => InstallAsync(wrong, TimeSpan.FromMinutes(10)));
        Assert.Equal(true, await ScalarAsync(wrong, "SELECT to_regnamespace('step5a_pilot') IS NULL"));

        await using var installed = await store.OpenAdminAsync();
        var duplicate = await Assert.ThrowsAsync<InvalidOperationException>(() => InstallAsync(installed, TimeSpan.FromMinutes(10)));
        Assert.Equal("The fresh test database has an unexpected C1-A installation.", duplicate.Message);

        var updatedGuard = Assert.IsType<string>(await ScalarAsync(installed, WriteGuardDefinitionSql));
        Assert.Throws<InvalidOperationException>(() => ReplaceOnce(updatedGuard, TerminalAnchor, TerminalRoot));
    }

    internal async Task AssertDirectAccessDeniedAsync()
    {
        await using var connection = new NpgsqlConnection(ExecutorConnection);
        await connection.OpenAsync();
        Assert.Equal(true, await ScalarAsync(connection, """
            SELECT NOT pg_has_role(current_user,'mega_record_audit_writer','MEMBER')
                AND NOT has_schema_privilege(current_user,'maintenance','CREATE')
                AND NOT has_schema_privilege(current_user,'step5a_pilot','CREATE')
                AND NOT has_database_privilege(current_user,current_database(),'CREATE')
                AND NOT has_table_privilege(current_user,'maintenance."AccountTerminalGrants"','INSERT,UPDATE,DELETE')
                AND NOT has_any_column_privilege(current_user,'maintenance."AccountTerminalGrants"','INSERT,UPDATE')
                AND NOT has_table_privilege(current_user,'maintenance."AccountPermissionGrants"','INSERT,UPDATE,DELETE')
                AND NOT has_any_column_privilege(current_user,'maintenance."AccountPermissionGrants"','INSERT,UPDATE')
                AND NOT has_table_privilege(current_user,'step5a_pilot.approval','INSERT,UPDATE,DELETE')
            """));
        await RejectAsync(connection, "UPDATE step5a_pilot.approval SET ends='infinity'", "42501");
        await RejectAsync(connection, """DELETE FROM maintenance."AccountTerminalGrants" """, "42501");
        await RejectAsync(connection, """INSERT INTO maintenance."AccountPermissionGrants" DEFAULT VALUES""", "42501");
        await RejectAsync(connection, "SET ROLE mega_record_audit_writer", "42501");
        await RejectAsync(connection, "SELECT step5a_pilot.revoke_grant()", "28000");

        await using var runtime = await store.Records.OpenApiRuntimeAsync();
        await RejectAsync(runtime, "SELECT step5a_pilot.revoke_grant()", "42501");
    }

    internal async Task RevokeSessionsAsync(SessionUser user)
    {
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>().RevokeAsync(user.Id, Guid.Empty, true);
    }

    internal async Task SetAuditFaultAsync(bool enable)
    {
        await using var connection = await store.OpenAdminAsync();
        // Leave the production triggers installed. Inject a missing permission audit so the actual deferred
        // C1 completion check must abort the transaction, including the preceding terminal audit.
        await ExecuteAsync(connection, enable ? """
            CREATE FUNCTION step5a_pilot.omit_permission_audit() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$ BEGIN RETURN NULL; END $fault$;
            CREATE TRIGGER zz_step5a_missing_permission_audit BEFORE INSERT ON maintenance."AuditEvents"
                FOR EACH ROW WHEN (NEW."EventKind" IN (10,11)) EXECUTE FUNCTION step5a_pilot.omit_permission_audit();
            """ : """
            DROP TRIGGER zz_step5a_missing_permission_audit ON maintenance."AuditEvents";
            DROP FUNCTION step5a_pilot.omit_permission_audit();
            """);
    }

    internal async Task AssertNoGrantsAsync()
    {
        await using var connection = await store.OpenAdminAsync();
        Assert.Equal(true, await ScalarAsync(connection, """
            SELECT NOT EXISTS(SELECT 1 FROM maintenance."AccountTerminalGrants")
                AND NOT EXISTS(SELECT 1 FROM maintenance."AccountPermissionGrants")
                AND NOT EXISTS(SELECT 1 FROM maintenance."AuditEvents" WHERE "ActorAccountId" IN ($1,$2))
            """, null, Operator.Id, Target.Id));
    }

    internal async Task<bool> IsLiveAsync(Guid target, Guid terminal, Guid location, string operation)
    {
        await using var observer = await store.OpenAdminAsync();
        // Read-only test observation of the real grant and selector. This is not an application authorization reader.
        return Assert.IsType<bool>(await ScalarAsync(observer, """
            SELECT EXISTS(
                SELECT 1 FROM maintenance."AccountPermissionGrants" p
                JOIN maintenance."AccountTerminalGrants" t ON t."Id"=p."TerminalGrantId"
                WHERE t."AccountId"=$1 AND t."TerminalId"=$2 AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=2
                    AND p."ResourceId"=$3 AND p."OperationKey"=$4 AND maintenance.authority_permission_live(p."Id"))
            """, null, target, terminal, location, operation));
    }

    internal async Task WaitForExpirationAsync()
    {
        await using var observer = await store.OpenAdminAsync();
        var seconds = Assert.IsType<double>(await ScalarAsync(observer,
            "SELECT greatest(extract(epoch FROM ends-clock_timestamp()),0)::double precision FROM step5a_pilot.approval"));
        await Task.Delay(TimeSpan.FromSeconds(seconds) + TimeSpan.FromMilliseconds(150));
    }

    internal async Task<string> AssertCommittedAsync(bool revoked)
    {
        await using var observer = await store.OpenAdminAsync();
        Assert.Equal(true, await ScalarAsync(observer, """
            SELECT (SELECT count(*) FROM maintenance."AccountTerminalGrants")=1
                AND (SELECT count(*) FROM maintenance."AccountPermissionGrants")=1
                AND NOT EXISTS(SELECT 1 FROM maintenance."PhysicalAssets")
                AND NOT EXISTS(SELECT 1 FROM maintenance."AssetInstallations")
                AND EXISTS(
                    SELECT 1 FROM step5a_pilot.approval a
                    JOIN maintenance."AccountTerminalGrants" t ON t."Id"=a.terminal_grant_id
                    JOIN maintenance."AccountPermissionGrants" p ON p."Id"=a.permission_id AND p."TerminalGrantId"=t."Id"
                    WHERE t."AccountId"=a.target_id AND t."TerminalId"=a.terminal_id
                        AND t."RoleCode"=5 AND t."SourceKind"=1 AND t."AuthoritySourcePermissionGrantId" IS NULL
                        AND t."ValidUntilUtc"=a.ends AND p."ValidUntilUtc"=a.ends
                        AND p."OperationKey"=a.operation AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=2
                        AND p."ResourceId"=a.location_id AND p."AssignmentKind"=1 AND NOT p."MayDelegate"
                        AND p."SourcePermissionGrantId" IS NULL AND p."DelegationAuthorityPermissionGrantId" IS NULL
                        AND (t."RevokedAtUtc" IS NOT NULL)=$1 AND (p."RevokedAtUtc" IS NOT NULL)=$1)
            """, null, revoked));
        Assert.Equal(revoked ? 6L : 3L, await ScalarAsync(observer,
            """SELECT count(*) FROM maintenance."AuditEvents" WHERE "ActorAccountId"=$1""", null, Operator.Id));
        var audit = await ScalarAsync(observer, """
            SELECT ta."Id"::text || '/' || pa."Id"::text || ' xid=' || proof."DatabaseTransactionId"::text
            FROM step5a_pilot.approval a
            JOIN maintenance."AccountTerminalGrants" t ON t."Id"=a.terminal_grant_id
            JOIN maintenance."AccountPermissionGrants" p ON p."Id"=a.permission_id
            JOIN maintenance."AuditEvents" ta ON ta."TargetTerminalGrantId"=t."Id"
            JOIN maintenance."AuditEvents" pa ON pa."TargetPermissionGrantId"=p."Id"
            JOIN maintenance."AuditEvents" proof ON proof."EventKind"=1
                AND proof."DatabaseTransactionId"=ta."DatabaseTransactionId"
                AND proof."CorrelationId"=ta."CorrelationId"
            WHERE ta."EventKind"=CASE WHEN $1 THEN 13 ELSE 12 END
                AND pa."EventKind"=CASE WHEN $1 THEN 11 ELSE 10 END
                AND ta."AuthorityTargetKind"=2 AND pa."AuthorityTargetKind"=3
                AND ta."ScopeTerminalId"=a.terminal_id AND pa."ScopeTerminalId"=a.terminal_id AND pa."AuthorityOperationCode"=12
                AND (NOT $1 OR t."RevokedAtUtc"=p."RevokedAtUtc")
                AND ($1 OR (ta."Id"=t."SourceAuditEventId" AND pa."Id"=p."GrantAuditEventId"))
                AND ta."DatabaseTransactionId"=pa."DatabaseTransactionId" AND ta."CorrelationId"=pa."CorrelationId"
                AND ta."ActorAccountId"=a.operator_id AND pa."ActorAccountId"=a.operator_id AND proof."ActorAccountId"=a.operator_id
                AND ta."ActorKind"=2 AND pa."ActorKind"=2 AND proof."ActorKind"=2
            """, null, revoked);
        return Assert.IsType<string>(audit);
    }

    private static async Task RejectAsync(NpgsqlConnection connection, string sql, string expected)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
        Assert.Equal(expected, error.SqlState);
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql,
        NpgsqlTransaction? transaction = null, params object[] parameters)
    {
        await using var command = Command(connection, sql, transaction, parameters);
        return await command.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql,
        NpgsqlTransaction? transaction = null, params object[] parameters)
    {
        await using var command = Command(connection, sql, transaction, parameters);
        await command.ExecuteNonQueryAsync();
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction, object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters) command.Parameters.AddWithValue(parameter);
        return command;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await using var connection = await store.OpenAdminAsync();
            using var names = new NpgsqlCommandBuilder();
            var role = names.QuoteIdentifier(executor);
            await using var transaction = await connection.BeginTransactionAsync();
            await ExecuteAsync(connection, $"""
                REVOKE EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid),maintenance.record_audit_assert_actor()
                    FROM {role};
                REVOKE EXECUTE ON FUNCTION step5a_pilot.grant_create(uuid,uuid,uuid,text),step5a_pilot.revoke_grant() FROM {role};
                REVOKE USAGE ON SCHEMA maintenance,step5a_pilot FROM {role};
                DROP ROLE {role};
                """, transaction);
            await transaction.CommitAsync();
        }
        finally
        {
            await store.DisposeAsync();
        }
    }

    private const string ApprovalSql = """
        CREATE SCHEMA step5a_pilot;
        REVOKE ALL ON SCHEMA step5a_pilot FROM PUBLIC;
        GRANT USAGE ON SCHEMA step5a_pilot TO mega_record_audit_writer;
        CREATE TABLE step5a_pilot.approval (
            singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
            operator_id uuid NOT NULL REFERENCES public."AspNetUsers"("Id"),
            target_id uuid NOT NULL REFERENCES public."AspNetUsers"("Id"),
            terminal_id uuid NOT NULL REFERENCES maintenance."Terminals"("Id"),
            location_id uuid NOT NULL,
            terminal_grant_id uuid NOT NULL,
            permission_id uuid NOT NULL,
            operation text NOT NULL DEFAULT 'personnel.asset.create-and-install'
                CHECK (operation='personnel.asset.create-and-install'),
            ends timestamptz NOT NULL CHECK (isfinite(ends)),
            CHECK (operator_id<>target_id),
            FOREIGN KEY (terminal_id,location_id) REFERENCES maintenance."Locations"("TerminalId","Id")
        );
        REVOKE ALL ON TABLE step5a_pilot.approval FROM PUBLIC;
        GRANT SELECT ON step5a_pilot.approval TO mega_record_audit_writer;

        CREATE FUNCTION step5a_pilot.operator_approval(require_current boolean) RETURNS step5a_pilot.approval
        LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $approve$
        DECLARE a step5a_pilot.approval;
        BEGIN
            SELECT * INTO STRICT a FROM step5a_pilot.approval;
            IF (maintenance.record_audit_assert_actor())."ActorAccountId" IS DISTINCT FROM a.operator_id
                OR NOT EXISTS(SELECT 1 FROM public."AspNetUsers" WHERE "Id"=a.operator_id AND "AccountKind"=1 AND "IsActive")
                OR (require_current AND a.ends<=clock_timestamp()) THEN
                RAISE EXCEPTION 'A2 operator and current approved pilot scope required.' USING ERRCODE='42501';
            END IF;
            RETURN a;
        END
        $approve$;
        ALTER FUNCTION step5a_pilot.operator_approval(boolean) OWNER TO mega_record_audit_writer;
        REVOKE ALL ON FUNCTION step5a_pilot.operator_approval(boolean) FROM PUBLIC;
        """;

    private const string TerminalAnchor = """
        IF NEW."SourceKind"=1 THEN
            RAISE EXCEPTION 'Operator bootstrap is not implemented or enabled in C1-A.' USING ERRCODE='42501';
        END IF;
        """;

    private const string TerminalRoot = """
        IF NEW."SourceKind"=1 THEN
            IF NOT EXISTS (SELECT 1 FROM step5a_pilot.operator_approval(true) a
                WHERE NEW."Id"=a.terminal_grant_id AND NEW."AccountId"=a.target_id
                    AND NEW."TerminalId"=a.terminal_id AND NEW."ValidUntilUtc"=a.ends
                    AND NEW."AccountKind"=1 AND NEW."RoleCode"=5 AND NEW."ScopeKind"=1 AND NEW."AccessMode"=1
                    AND NEW."AuthoritySourcePermissionGrantId" IS NULL) THEN
                RAISE EXCEPTION 'Terminal bootstrap outside the approved pilot.' USING ERRCODE='42501';
            END IF;
            NEW."SourceAuditEventId":=gen_random_uuid();
            RETURN NEW;
        END IF;
        """;

    private const string PermissionAnchor = """
        IF NEW."AssignmentKind"=1 THEN
            RAISE EXCEPTION 'Operator bootstrap is not implemented or enabled in C1-A.' USING ERRCODE='42501';
        END IF;
        """;

    private const string PermissionRoot = """
        IF NEW."AssignmentKind"=1 THEN
            IF NOT EXISTS (SELECT 1 FROM step5a_pilot.operator_approval(true) a
                WHERE NEW."Id"=a.permission_id AND parent."Id"=a.terminal_grant_id
                    AND parent."SourceKind"=1 AND parent."AccountId"=a.target_id AND parent."TerminalId"=a.terminal_id
                    AND NEW."OperationKey"=a.operation AND NEW."ResourceSelectorKind"=2
                    AND NEW."ResourceKind"=2 AND NEW."ResourceId"=a.location_id AND NOT NEW."MayDelegate"
                    AND NEW."ValidUntilUtc"=a.ends AND NEW."SourcePermissionGrantId" IS NULL
                    AND NEW."DelegationAuthorityPermissionGrantId" IS NULL) THEN
                RAISE EXCEPTION 'Permission bootstrap outside the approved pilot.' USING ERRCODE='42501';
            END IF;
            NEW."GrantAuditEventId":=gen_random_uuid();
            RETURN NEW;
        END IF;
        """;

    private const string RevocationAnchor = """IF TG_OP='UPDATE' THEN""";

    private const string RevocationCheck = """
        IF TG_OP='UPDATE' THEN
            IF TG_TABLE_NAME='AccountTerminalGrants' THEN
                IF OLD."SourceKind"=1 THEN
                    IF NOT EXISTS (SELECT 1 FROM step5a_pilot.operator_approval(false) a WHERE a.terminal_grant_id=OLD."Id") THEN
                        RAISE EXCEPTION 'Terminal revocation outside the approved pilot.' USING ERRCODE='42501';
                    END IF;
                END IF;
            ELSIF TG_TABLE_NAME='AccountPermissionGrants' THEN
                IF OLD."AssignmentKind"=1 THEN
                    IF NOT EXISTS (SELECT 1 FROM step5a_pilot.operator_approval(false) a WHERE a.permission_id=OLD."Id") THEN
                        RAISE EXCEPTION 'Permission revocation outside the approved pilot.' USING ERRCODE='42501';
                    END IF;
                END IF;
            END IF;
        """;

    private const string LiveAnchor = """OR p."RevokedAtUtc" IS NOT NULL OR t."RevokedAtUtc" IS NOT NULL""";

    private const string LiveCheck = """
        OR p."RevokedAtUtc" IS NOT NULL OR t."RevokedAtUtc" IS NOT NULL
        OR ((p."AssignmentKind"=1 OR t."SourceKind"=1) AND NOT EXISTS (
            SELECT 1 FROM step5a_pilot.approval a
            JOIN maintenance."AuditEvents" ta ON ta."Id"=t."SourceAuditEventId" AND ta."EventKind"=12
                AND ta."TargetTerminalGrantId"=t."Id" AND ta."ActorAccountId"=a.operator_id AND ta."ActorKind"=2
            JOIN maintenance."AuditEvents" pa ON pa."Id"=p."GrantAuditEventId" AND pa."EventKind"=10
                AND pa."TargetPermissionGrantId"=p."Id" AND pa."ActorAccountId"=a.operator_id AND pa."ActorKind"=2
                AND pa."DatabaseTransactionId"=ta."DatabaseTransactionId" AND pa."CorrelationId"=ta."CorrelationId"
            JOIN maintenance."AuditEvents" actor ON actor."EventKind"=1 AND actor."ActorAccountId"=a.operator_id
                AND actor."DatabaseTransactionId"=ta."DatabaseTransactionId" AND actor."CorrelationId"=ta."CorrelationId"
            JOIN maintenance."Locations" l ON l."TerminalId"=a.terminal_id AND l."Id"=a.location_id
            WHERE t."SourceKind"=1 AND p."AssignmentKind"=1
                AND t."Id"=a.terminal_grant_id AND t."AccountId"=a.target_id AND t."TerminalId"=a.terminal_id
                AND t."RoleCode"=5 AND t."AccessMode"=1 AND t."ScopeKind"=1
                AND p."Id"=a.permission_id AND p."OperationKey"=a.operation
                AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=2 AND p."ResourceId"=a.location_id AND NOT p."MayDelegate"
                AND a.ends=t."ValidUntilUtc" AND a.ends=p."ValidUntilUtc" AND a.ends>clock_timestamp()
                AND ta."ScopeTerminalId"=a.terminal_id AND pa."ScopeTerminalId"=a.terminal_id AND pa."AuthorityOperationCode"=12))
        """;

    private const string FunctionsSql = """
        CREATE FUNCTION step5a_pilot.grant_create(target uuid, terminal uuid, location uuid, operation_key text) RETURNS void
        LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $grant$
        DECLARE a step5a_pilot.approval;
        BEGIN
            a := step5a_pilot.operator_approval(true);
            IF ROW(target,terminal,location,operation_key) IS DISTINCT FROM ROW(a.target_id,a.terminal_id,a.location_id,a.operation) THEN
                RAISE EXCEPTION 'Request does not match the approved pilot scope.' USING ERRCODE='42501';
            END IF;
            INSERT INTO maintenance."AccountTerminalGrants"
                ("Id","AccountId","TerminalId","AccountKind","RoleCode","ScopeKind","AccessMode","ValidUntilUtc","SourceKind")
                VALUES (a.terminal_grant_id,a.target_id,a.terminal_id,1,5,1,1,a.ends,1);
            INSERT INTO maintenance."AccountPermissionGrants"
                ("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","ResourceKind","ResourceId","MayDelegate","ValidUntilUtc","AssignmentKind")
                VALUES (a.permission_id,a.terminal_grant_id,a.operation,2,2,a.location_id,false,a.ends,1);
        END
        $grant$;

        CREATE FUNCTION step5a_pilot.revoke_grant() RETURNS void
        LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $revoke$
        DECLARE a step5a_pilot.approval;
        BEGIN
            a := step5a_pilot.operator_approval(false);
            UPDATE maintenance."AccountTerminalGrants" SET "RevokedAtUtc"=statement_timestamp()
                WHERE "Id"=a.terminal_grant_id AND "RevokedAtUtc" IS NULL;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'No active pilot grant to revoke.' USING ERRCODE='23514';
            END IF;
        END
        $revoke$;

        ALTER FUNCTION step5a_pilot.grant_create(uuid,uuid,uuid,text) OWNER TO mega_record_audit_writer;
        ALTER FUNCTION step5a_pilot.revoke_grant() OWNER TO mega_record_audit_writer;
        REVOKE ALL ON FUNCTION step5a_pilot.grant_create(uuid,uuid,uuid,text),step5a_pilot.revoke_grant() FROM PUBLIC;
        """;
}
