using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.Infrastructure.Authorization;

// Deliberately not registered in production. No caller-supplied Allow/Found/plan is accepted.
public sealed class PostgresScopedInventoryQueries(MaintenanceContext context, IInventoryQueryPlanner planner) : IInventoryQueries
{
    public async Task<InventoryQueryResult> ReadAsync(InventoryQueryRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!InventoryQueryBinding.IsValid(request)) return InventoryQueryResult.Empty(InventoryReadOutcome.InvalidRequest);
        try
        {
            var result = await ReadSnapshotAsync(request, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return InventoryQueryResult.Empty(InventoryReadOutcome.Unavailable);
        }
    }

    private async Task<InventoryQueryResult> ReadSnapshotAsync(InventoryQueryRequest request, CancellationToken ct)
    {
        // Ordinary locator/read consistency only. An active operation UOW requires the separately
        // approved C1-C binding/revalidation/audit protocol; never commit another caller's transaction.
        if (context.Database.CurrentTransaction is not null) return InventoryQueryResult.Empty(InventoryReadOutcome.Unavailable);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", ct);
        var observed = new DateTimeOffset(await context.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync(ct));
        var planned = await planner.PlanInventoryAsync(request, observed, ct);
        ct.ThrowIfCancellationRequested();
        if (!planned.Decision.IsAllowed)
        {
            var outcome = planned.Decision.Outcome == AuthorizationOutcome.Unavailable ? InventoryReadOutcome.Unavailable
                : planned.Decision.Reason == AuthorizationReason.InvalidRequest ? InventoryReadOutcome.InvalidRequest
                : request.ParentTerminalId is not null || request.Kind == InventoryReadKind.Detail ? InventoryReadOutcome.NotFound : InventoryReadOutcome.Denied;
            return InventoryQueryResult.Empty(outcome);
        }
        if (planned.Plan is not { } plan || plan.Request != request || plan.ObservedAtUtc != observed || plan.Paths.IsDefaultOrEmpty
            || plan.Paths.Any(p => p.TerminalId == Guid.Empty || p.AssetId == Guid.Empty))
            return InventoryQueryResult.Empty(InventoryReadOutcome.Unavailable);
        if (request.ParentTerminalId is not null && !await context.Database.SqlQueryRaw<bool>(ScopedInventorySql.Parent, Parameters(plan)).SingleAsync(ct))
            return InventoryQueryResult.Empty(InventoryReadOutcome.NotFound);
        var historical = request.AsOfUtc is not null;
        if (await context.Database.SqlQueryRaw<bool>(ScopedInventorySql.Integrity(historical), Parameters(plan)).SingleAsync(ct))
            return InventoryQueryResult.Empty(InventoryReadOutcome.Unavailable);

        InventoryQueryResult result;
        if (request.Kind == InventoryReadKind.Count)
            result = new(InventoryReadOutcome.Success, [], await context.Database.SqlQueryRaw<long>(ScopedInventorySql.Count(historical), Parameters(plan)).SingleAsync(ct), []);
        else if (request.Kind == InventoryReadKind.Distinct)
            result = new(InventoryReadOutcome.Success, [], Values: [.. await context.Database.SqlQueryRaw<string?>(ScopedInventorySql.Distinct(historical, request.DistinctField), Parameters(plan)).ToArrayAsync(ct)]);
        else result = await ReadItemsAsync(plan, ct);
        ct.ThrowIfCancellationRequested();
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<InventoryQueryResult> ReadItemsAsync(AuthorizedInventoryPlan plan, CancellationToken ct)
    {
        var request = plan.Request;
        var sql = ScopedInventorySql.Projection(request.AsOfUtc is not null, request.Sort);
        ImmutableArray<InventoryItem> items;
        if (request.AsOfUtc is not null)
        {
            var rows = await context.Database.SqlQueryRaw<HistoricalRow>(sql, Parameters(plan)).AsNoTracking().ToArrayAsync(ct);
            items = [.. rows.Select(r => new InventoryItem.Historical(r.InstallationId, r.AssetId, r.DisplayName, r.LocationId,
                Locations(r.LocationIds, r.LocationNames), r.PositionDisplayName, r.PositionTagNumber))];
        }
        else
        {
            var rows = await context.Database.SqlQueryRaw<CurrentRow>(sql, Parameters(plan)).AsNoTracking().ToArrayAsync(ct);
            items = [.. rows.Select(r => new InventoryItem.Current(r.AssetId, r.DisplayName, r.LocationId,
                Locations(r.LocationIds, r.LocationNames), r.PositionDisplayName, r.PositionTagNumber))];
        }
        if (request.Kind == InventoryReadKind.Detail)
            return items.IsEmpty ? InventoryQueryResult.Empty(InventoryReadOutcome.NotFound) : new(InventoryReadOutcome.Success, items, Values: []);
        InventoryCursor? cursor = null;
        if (items.Length > request.PageSize)
        {
            // Trim only the bounded extra AUTHORIZED page sentinel, never filter by authority in memory.
            items = items.RemoveAt(items.Length - 1);
            var last = items[^1];
            var (name, id) = last switch
            {
                InventoryItem.Current current => (current.DisplayName, current.AssetId),
                InventoryItem.Historical historical => (historical.DisplayName, historical.AssetId),
                _ => throw new InvalidOperationException("Unknown internal projection.")
            };
            cursor = new(request.Account.UserId, request.SessionId, request.Operation, InventoryQueryBinding.FilterHash(request),
                request.AsOfUtc, request.Sort, StaticAuthorityPolicy.Version, name, id);
        }
        return new(InventoryReadOutcome.Success, items, Values: [], NextCursor: cursor);
    }

    private static ImmutableArray<InventoryLocation> Locations(Guid[] ids, string[] names)
    {
        if (ids.Length == 0 || ids.Length != names.Length) throw new InvalidOperationException("Incomplete internal path.");
        return [.. ids.Select((id, index) => new InventoryLocation(id, names[index]))];
    }

    private static object[] Parameters(AuthorizedInventoryPlan plan)
    {
        var request = plan.Request;
        return [
            new NpgsqlParameter("paths", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(plan.Paths) },
            Parameter("as_of", NpgsqlDbType.TimestampTz, request.AsOfUtc?.UtcDateTime),
            Parameter("parent", NpgsqlDbType.Uuid, request.ParentTerminalId),
            Parameter("terminal", NpgsqlDbType.Uuid, request.Filter.TerminalId),
            Parameter("asset", NpgsqlDbType.Uuid, request.Filter.AssetId),
            Parameter("location", NpgsqlDbType.Uuid, request.Filter.LocationId),
            Parameter("position", NpgsqlDbType.Uuid, request.Filter.PositionId),
            Parameter("search", NpgsqlDbType.Text, request.Filter.Search),
            Parameter("after_asset", NpgsqlDbType.Uuid, request.Cursor?.LastAssetId),
            Parameter("after_name", NpgsqlDbType.Text, request.Cursor?.LastDisplayName),
            new NpgsqlParameter("take", NpgsqlDbType.Integer) { Value = request.Kind == InventoryReadKind.Detail ? 1 : request.PageSize + 1 }
        ];
    }
    private static NpgsqlParameter Parameter(string name, NpgsqlDbType type, object? value) => new(name, type) { Value = value ?? DBNull.Value };

    private sealed record CurrentRow(Guid AssetId, string DisplayName, Guid LocationId, Guid[] LocationIds,
        string[] LocationNames, string? PositionDisplayName, string? PositionTagNumber);
    private sealed record HistoricalRow(Guid InstallationId, Guid AssetId, string DisplayName, Guid LocationId,
        Guid[] LocationIds, string[] LocationNames, string? PositionDisplayName, string? PositionTagNumber);
}
