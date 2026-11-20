using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.Application.Authorization;

public static class InventoryQueryBinding
{
    public static string FilterHash(InventoryQueryRequest request) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        JsonSerializer.Serialize(new { request.Kind, request.Filter, request.ParentTerminalId, request.Sort }))));

    public static bool IsValid(InventoryQueryRequest? request) => request is { Account: { } account, Filter: { } filter }
        && account.UserId != Guid.Empty && AccountKinds.IsValid(account.AccountKind) && account.IsActive && account.HasValidSession
        && request.SessionId != Guid.Empty && request.Operation.IsValid && Enum.IsDefined(request.Kind) && Enum.IsDefined(request.Sort)
        && Enum.IsDefined(request.DistinctField) && request.PageSize is >= 1 and <= 100 && request.ParentTerminalId != Guid.Empty
        && filter.AssetId != Guid.Empty && filter.TerminalId != Guid.Empty && filter.LocationId != Guid.Empty && filter.PositionId != Guid.Empty
        && (request.Kind != InventoryReadKind.Detail || filter.AssetId is not null)
        && (request.Kind != InventoryReadKind.Search || filter.Search is not null)
        && (request.AsOfUtc is null || request.ParentTerminalId is not null)
        && (request.Cursor is null || (request.Kind is InventoryReadKind.List or InventoryReadKind.Search or InventoryReadKind.Page
            && CursorMatches(request, request.Cursor)));

    public static bool CursorMatches(InventoryQueryRequest request, InventoryCursor cursor) =>
        cursor.AccountId == request.Account.UserId && cursor.SessionId == request.SessionId && cursor.Operation == request.Operation
        && cursor.FilterHash == FilterHash(request) && cursor.AsOfUtc == request.AsOfUtc && cursor.Sort == request.Sort
        && cursor.PolicyVersion == StaticAuthorityPolicy.Version && cursor.LastAssetId != Guid.Empty && cursor.LastDisplayName is not null;
}
