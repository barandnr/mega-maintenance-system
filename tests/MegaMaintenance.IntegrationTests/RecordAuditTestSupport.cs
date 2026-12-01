using MegaMaintenance.Application.Identity;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class RecordAuditTestStore(InstallationTestStore installations) : IAsyncDisposable
{
    internal const string Migration = "20261118063039_AddRecordResponsibilityAudit";
    internal const string RuntimeMigration = "20261118110508_SeparateRecordAuditRuntime";
    internal const string MembershipMigration = "20261118130110_EnforceRecordAuditMembership";
    internal const string Writer = "mega_record_audit_writer";
    internal InstallationTestStore Installations { get; } = installations;
    internal AuthApiFactory Factory => Installations.Positions.Factory;
    internal string ConnectionString => Installations.ConnectionString;
    internal SessionGrant Session { get; private set; } = null!;
    internal Guid OrganizationId { get; } = Guid.NewGuid();
    internal Guid PositionId { get; private set; }
    internal Guid InstallationId { get; private set; }

    internal static async Task<RecordAuditTestStore> CreateAsync(string validatedConnection, bool migrate = true,
        bool identityFirst = false, bool seedRecords = true)
    {
        if (identityFirst)
        {
            validatedConnection = await HistoryTestSupport.CreateDatabaseAsync(validatedConnection);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddIdentityStorage(validatedConnection);
            await using var provider = services.BuildServiceProvider();
            await using var identityFirstScope = provider.CreateAsyncScope();
            await identityFirstScope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Database.MigrateAsync();
        }
        var store = new RecordAuditTestStore(await InstallationTestStore.CreateAsync(validatedConnection, isolated: !identityFirst,
            seedAsset: seedRecords));
        if (seedRecords)
        {
            store.PositionId = await store.Installations.Positions.InsertAsync();
            store.InstallationId = await store.Installations.InstallAsync(position: store.PositionId);
        }
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        if (!identityFirst) await identity.Database.MigrateAsync();
        await HistoryTestEnvironment.GrantApiIdentityAsync(store.ConnectionString);
        var maintenance = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        if (seedRecords)
        {
            maintenance.Organizations.Add(Organization.Create(store.OrganizationId, "Synthetic legacy organization", TimeProvider.System));
            await maintenance.SaveChangesAsync();
            var user = await SessionTestAccounts.CreateAsync(store.Factory.Services);
            store.Session = (await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>()
                .LoginAsync(user.UserName, SessionTestAccounts.Password))!;
            Assert.NotNull(store.Session);
        }
        if (migrate)
        {
            await maintenance.GetService<IMigrator>().MigrateAsync(MembershipMigration);
            // Do not let missing schema USAGE mask the evidence table/function ACL assertions.
            await maintenance.Database.ExecuteSqlRawAsync("GRANT USAGE ON SCHEMA maintenance TO mega_history_runtime");
        }
        return store;
    }

    internal Task<NpgsqlConnection> OpenAsync(bool runtime = false) => Installations.OpenAsync(runtime);

    internal async Task<NpgsqlConnection> OpenApiRuntimeAsync()
    {
        var connection = new NpgsqlConnection(HistoryTestEnvironment.ApiRuntimeConnection(ConnectionString));
        await connection.OpenAsync();
        return connection;
    }

    internal async Task GrantSyntheticApiMutationAsync()
    {
        await using var connection = await OpenAsync();
        // Only the existing test-assembly endpoint uses this grant. No production business DML is opened.
        await HistoryTestSupport.ExecuteAsync(connection, "GRANT INSERT ON maintenance.\"Terminals\" TO mega_app_runtime");
    }

    internal async Task<Guid> BeginActorAsync(NpgsqlConnection connection, SessionGrant? session = null)
    {
        var grant = session ?? Session;
        await using var command = new NpgsqlCommand("SELECT maintenance.record_audit_begin_actor(@account,@session)", connection);
        command.Parameters.AddWithValue("account", grant.User.Id);
        command.Parameters.AddWithValue("session", grant.SessionId);
        return Assert.IsType<Guid>(await command.ExecuteScalarAsync());
    }

    internal static NpgsqlCommand InsertTerminal(NpgsqlConnection connection, Guid id) => new($"""
        INSERT INTO maintenance."Terminals"("Id","DisplayName","CreatedAtUtc")
        VALUES('{id}','Synthetic provenance terminal',clock_timestamp())
        """, connection);

    internal async Task<RecordResponsibility[]> ResponsibilitiesAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().RecordResponsibilities.AsNoTracking().ToArrayAsync();
    }

    internal async Task<AuditEvent[]> AuditsAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        // This fixture deliberately stays at the B2.7 migration boundary. Project the newer read model
        // without requiring C1 columns in that historical schema; C1 tests query the latest table directly.
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().AuditEvents.FromSqlRaw("""
            SELECT a.*,0 AS "AuthorityTargetKind",NULL::uuid AS "TargetAssociationId",NULL::uuid AS "TargetMembershipAccountId",
                NULL::uuid AS "TargetTerminalGrantId",NULL::uuid AS "TargetPermissionGrantId",NULL::integer AS "AuthorityOperationCode",
                NULL::uuid AS "AuthoritySourcePermissionGrantId",NULL::uuid AS "DelegationAuthorityPermissionGrantId"
            FROM maintenance."AuditEvents" a
            """).AsNoTracking().ToArrayAsync();
    }

    internal async Task<bool> TerminalExistsAsync(Guid id)
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().Terminals.AnyAsync(row => row.Id == id);
    }

    internal async Task MigrateAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().GetService<IMigrator>().MigrateAsync(MembershipMigration);
    }

    internal static Task ThroughB26Async(MaintenanceContext context) =>
        context.GetService<IMigrator>().MigrateAsync(InstallationTestStore.Migration);

    internal sealed class ServerActor(SessionGrant? session) : IRecordActorContext
    {
        public RecordActorSession? Current => session is null ? null : new(session.User.Id, session.SessionId);
    }

    public ValueTask DisposeAsync() => Installations.DisposeAsync();
}
