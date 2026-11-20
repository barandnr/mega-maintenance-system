using System.Collections.Immutable;
using System.Data;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

// Real synthetic inventory/account/session/association data. Authority grants, verified relationship
// and source-chain evidence below are TEST-ONLY contracts, never seeded or bootstrapped DB authority.
internal sealed class ScopedInventoryTestData(AuthorityTestStore store) : IAsyncDisposable, IOperationCatalog, IAuthorizationEvidenceReader
{
    internal AuthorityTestStore Store { get; } = store;
    internal Guid TerminalId => Store.TerminalId;
    internal Guid OtherTerminalId => Store.Records.Installations.OtherTerminalId;
    internal Guid LocationId => Store.Records.Installations.LocationId;
    internal Guid OtherLocationId => Store.Records.Installations.OtherLocationId;
    internal Guid AssetId => Store.Records.Installations.AssetId;
    internal Guid InstallationId => Store.Records.InstallationId;
    internal Guid PositionId => Store.Records.PositionId;
    internal ImmutableArray<CompleteAuthorityPath> Paths { get; set; }
    internal Action? AfterEvidence { get; set; }
    internal bool MissingEvidence { get; set; }

    internal static async Task<ScopedInventoryTestData> CreateAsync(string validatedConnection)
    {
        var data = new ScopedInventoryTestData(await AuthorityTestStore.CreateAsync(validatedConnection));
        Guid association = default;
        await data.MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_record_audit_writer");
            association = await data.Store.AssociationAsync(connection);
            await AuthorityTestStore.MembershipAsync(connection, data.Store.Records.Session.User.Id, data.Store.OrganizationId);
        });
        data.Paths = [data.CompleteSyntheticPath(association)];
        return data;
    }

    internal InventoryQueryRequest Request(InventoryReadKind kind = InventoryReadKind.List, InventoryFilter? filter = null,
        DateTimeOffset? asOf = null, Guid? parent = null) =>
        new(new(Store.Records.Session.User.Id, AccountKind.Customer, true, true), Store.Records.Session.SessionId,
            new(asOf is null ? "customer.inventory.read" : "customer.inventory.history.read"), kind, filter ?? new(),
            asOf is not null ? parent ?? TerminalId : parent, asOf);

    internal void UseHistory(DateTimeOffset asOf)
    {
        var path = Paths[0];
        var key = new OperationKey("customer.inventory.history.read");
        Paths = [path with
        {
            TerminalGrant = path.TerminalGrant with { AccessMode = ResourceAccessMode.Historical, HistoricalWindow = new(asOf.AddSeconds(-1), asOf.AddSeconds(1)) },
            PermissionGrant = path.PermissionGrant with { Operation = key },
            Source = path.Source! with { Operation = key }
        }];
    }

    internal CompleteAuthorityPath CompleteSyntheticPath(Guid association, Guid? organization = null, Guid? account = null)
    {
        var request = Request();
        var accountId = account ?? request.Account.UserId;
        var scope = new AuthorityScopeReference.OrganizationTerminal(organization ?? Store.OrganizationId, TerminalId, association);
        var period = new AuthorityPeriod(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(2));
        var grant = new TerminalAuthorityGrant(Guid.NewGuid(), accountId, AccountKind.Customer,
            BusinessRole.CustomerTerminalEmployee, scope, ResourceAccessMode.Current, period, false);
        var permission = new PermissionAuthorityGrant(Guid.NewGuid(), grant.Id, request.Operation, new PermissionSelector.TerminalAll(), period, false);
        return new(grant, permission, new(accountId, scope.OrganizationId, period, false),
            new(association, scope.OrganizationId, TerminalId, period), new(scope, period),
            new(grant.Id, permission.Id, request.Operation, scope, period, AuthoritySourceState.Live));
    }

    internal MaintenanceContext Context(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(Store.ConnectionString).AddInterceptors(interceptors).Options);
    internal OperationAuthorizer Engine() => new(this, this, TimeProvider.System);

    internal async Task MutateAsync(IsolationLevel isolation, Func<NpgsqlConnection, Task> action)
    {
        await using var connection = await Store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(isolation);
        await Store.Records.BeginActorAsync(connection);
        await action(connection);
        await transaction.CommitAsync();
    }

    internal async Task<Guid> AddAssetAsync(string name, Guid? terminal = null, Guid? id = null, Guid? location = null, Guid? position = null)
    {
        var asset = id ?? Guid.NewGuid();
        await MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await using var insert = AssetTestStore.InsertCommand(connection, asset, "Synthetic-hidden-serial", 1);
            insert.Parameters["name"].Value = name;
            await insert.ExecuteNonQueryAsync();
            await using var open = Store.Records.Installations.OpenCommand(connection, asset,
                terminal: terminal ?? TerminalId, location: location ?? (terminal == OtherTerminalId ? OtherLocationId : LocationId), position: position);
            await open.ExecuteScalarAsync();
        });
        return asset;
    }

    internal async Task<Guid> AddLocationAsync(string name, Guid? parent = null)
    {
        var id = Guid.NewGuid();
        await MutateAsync(IsolationLevel.Serializable, async connection =>
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO maintenance."Locations"("Id","TerminalId","ParentId","DisplayName","CreatedAtUtc")
                VALUES(@id,@terminal,@parent,@name,clock_timestamp())
                """, connection);
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("terminal", TerminalId);
            command.Parameters.AddWithValue("parent", NpgsqlTypes.NpgsqlDbType.Uuid, parent is { } value ? value : DBNull.Value);
            command.Parameters.AddWithValue("name", name);
            await command.ExecuteNonQueryAsync();
        });
        return id;
    }

    internal Task CloseAsync(Guid asset, Guid installation) => MutateAsync(IsolationLevel.ReadCommitted, async connection =>
    {
        await using var command = InstallationTestStore.CloseCommand(connection, asset, installation);
        await command.ExecuteNonQueryAsync();
    });
    internal async Task<DateTimeOffset> DatabaseNowAsync()
    {
        await using var context = Context();
        return new(await context.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync());
    }
    public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var history = operation.Value == "customer.inventory.history.read";
        return Task.FromResult<OperationDefinition?>(new(operation, AccountKind.Customer, ResourceVisibility.SharedPhysical,
            history ? ResourceAccessMode.Historical : ResourceAccessMode.Current)
        {
            TypedMetadata = new(AuthorityResourceKind.PhysicalAsset, history ? AuthorizationTargetKind.HistoricalSnapshot : AuthorizationTargetKind.Collection,
            history ? AuthorityProjection.HistoricalInventorySnapshot : AuthorityProjection.CurrentInventory)
        });
    }
    public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default) => throw new InvalidOperationException("No GUID fallback.");
    public Task<InventoryAuthorityEvidence?> ReadInventoryAsync(InventoryAuthorityRequest request, CancellationToken cancellationToken = default)
    {
        AfterEvidence?.Invoke();
        return Task.FromResult<InventoryAuthorityEvidence?>(MissingEvidence ? null : new(request, Paths));
    }
    public ValueTask DisposeAsync() => Store.DisposeAsync();
}
