using System.Collections.Immutable;

namespace MegaMaintenance.Application.Authorization;

// Internal server requests/read models, not HTTP bindings or externally trusted cursor tokens.
public enum InventoryReadKind { Detail = 1, List, Count, Search, Distinct, Page }
public enum InventorySort { AssetIdAscending = 1, AssetIdDescending, DisplayNameAscending, DisplayNameDescending }
public enum InventoryDistinctField { AssetDisplayName = 1, LocationDisplayName, PositionDisplayName, PositionTagNumber }
public enum InventoryReadOutcome { Success, NotFound, Denied, InvalidRequest, Unavailable }

public sealed record InventoryFilter(Guid? AssetId = null, Guid? TerminalId = null, Guid? LocationId = null,
    Guid? PositionId = null, string? Search = null);

public sealed record InventoryQueryRequest(AccountSecurityContext Account, Guid SessionId, OperationKey Operation,
    InventoryReadKind Kind, InventoryFilter Filter, Guid? ParentTerminalId = null, DateTimeOffset? AsOfUtc = null,
    InventorySort Sort = InventorySort.DisplayNameAscending, int PageSize = 100,
    InventoryDistinctField DistinctField = InventoryDistinctField.AssetDisplayName, InventoryCursor? Cursor = null);

public sealed record InventoryAuthorityRequest(AccountSecurityContext Account, Guid SessionId, OperationKey Operation,
    Guid? ParentTerminalId, DateTimeOffset? AsOfUtc);
public sealed record InventoryAuthorityEvidence(InventoryAuthorityRequest Request, ImmutableArray<CompleteAuthorityPath> Paths);

// The engine admits an entire path before emitting a symbolic row binding. These are not raw grants.
public sealed record InventoryPathPredicate(Guid TerminalId, Guid? AssetId);

public sealed class AuthorizedInventoryPlan
{
    internal AuthorizedInventoryPlan(InventoryQueryRequest request, DateTimeOffset observedAtUtc, ImmutableArray<InventoryPathPredicate> paths)
    {
        Request = request;
        ObservedAtUtc = observedAtUtc;
        Paths = paths;
    }
    public InventoryQueryRequest Request { get; }
    public DateTimeOffset ObservedAtUtc { get; }
    public ImmutableArray<InventoryPathPredicate> Paths { get; }
}

public sealed record InventoryPlanResult(AuthorizationDecision Decision, AuthorizedInventoryPlan? Plan = null);

public interface IInventoryQueryPlanner
{
    Task<InventoryPlanResult> PlanInventoryAsync(InventoryQueryRequest request, DateTimeOffset observedAtUtc,
        CancellationToken cancellationToken = default);
}

public interface IInventoryQueries
{
    Task<InventoryQueryResult> ReadAsync(InventoryQueryRequest request, CancellationToken cancellationToken = default);
}

// Data only. C1-C/HTTP must add Data Protection binding and fresh transaction-bound authorization.
public sealed record InventoryCursor(Guid AccountId, Guid SessionId, OperationKey Operation, string FilterHash,
    DateTimeOffset? AsOfUtc, InventorySort Sort, int PolicyVersion, string LastDisplayName, Guid LastAssetId);

public sealed record InventoryLocation(Guid LocationId, string DisplayName);
public abstract record InventoryItem
{
    private InventoryItem() { }
    public sealed record Current(Guid AssetId, string DisplayName, Guid LocationId, ImmutableArray<InventoryLocation> LocationPath,
        string? PositionDisplayName, string? PositionTagNumber) : InventoryItem;
    public sealed record Historical(Guid InstallationId, Guid AssetId, string DisplayName, Guid LocationId,
        ImmutableArray<InventoryLocation> OpeningLocationPath, string? OpeningPositionDisplayName, string? OpeningPositionTagNumber) : InventoryItem;
}

public sealed record InventoryQueryResult(InventoryReadOutcome Outcome, ImmutableArray<InventoryItem> Items,
    long? Count = null, ImmutableArray<string?> Values = default, InventoryCursor? NextCursor = null)
{
    public static InventoryQueryResult Empty(InventoryReadOutcome outcome) => new(outcome, [], Values: []);
}
