using System.Buffers.Binary;
using System.Text;
using MegaMaintenance.Domain.Authorization;

namespace MegaMaintenance.Application.Authorization.Proof;

internal sealed record InventoryProofRequest(InventoryFilter Filter, DateTimeOffset? AsOfUtc = null,
    InventorySort Sort = InventorySort.DisplayNameAscending, int PageSize = 100,
    InventoryDistinctField DistinctField = InventoryDistinctField.AssetDisplayName, InventoryCursor? Cursor = null);

internal static class InventoryProofPayloadCodec
{
    internal const int MaximumPayloadSize = 2048;
    private const ushort Version = 1;
    private const int MaximumSearchBytes = 256;
    private const ushort AssetBit = 1 << 0;
    private const ushort TerminalBit = 1 << 1;
    private const ushort LocationBit = 1 << 2;
    private const ushort PositionBit = 1 << 3;
    private const ushort SearchBit = 1 << 4;
    private const ushort AsOfBit = 1 << 5;
    private const ushort SupportedBits = AssetBit | TerminalBit | LocationBit | PositionBit | SearchBit | AsOfBit;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static byte[] Encode(InventoryProofRequest request, InventoryProofOperation operation,
        InventoryReadKind kind, InventoryProofScope scope)
    {
        Validate(request, operation, kind, scope);
        var filter = request.Filter;
        var presence = Presence(request);
        Span<byte> payload = stackalloc byte[MaximumPayloadSize];
        BinaryPrimitives.WriteUInt16BigEndian(payload, Version);
        BinaryPrimitives.WriteUInt16BigEndian(payload[2..], presence);
        var remaining = payload[4..];
        WriteGuid(ref remaining, filter.AssetId);
        WriteGuid(ref remaining, filter.TerminalId);
        WriteGuid(ref remaining, filter.LocationId);
        WriteGuid(ref remaining, filter.PositionId);
        if (filter.Search is { } search)
        {
            var length = Utf8.GetBytes(search, remaining[2..]);
            BinaryPrimitives.WriteUInt16BigEndian(remaining, checked((ushort)length));
            remaining = remaining[(2 + length)..];
        }
        if (request.AsOfUtc is { } asOf)
        {
            BinaryPrimitives.WriteInt64BigEndian(remaining, ProofWireTime.ToMicroseconds(asOf));
            remaining = remaining[8..];
        }
        var (sort, pageSize, distinctField) = CanonicalOptions(request, kind);
        remaining[0] = (byte)sort;
        BinaryPrimitives.WriteUInt16BigEndian(remaining[1..], (ushort)pageSize);
        remaining[3] = (byte)distinctField;
        return payload[..(payload.Length - remaining.Length + 4)].ToArray();
    }

    internal static InventoryProofRequest Decode(ReadOnlySpan<byte> payload, InventoryProofOperation operation,
        InventoryReadKind kind, InventoryProofScope scope)
    {
        if (payload.Length > MaximumPayloadSize)
            throw new FormatException("Inventory proof payload exceeds the v1 limit.");

        var reader = new PayloadReader(payload);
        if (reader.ReadUInt16() != Version)
            throw new FormatException("Unsupported inventory proof payload version.");
        var presence = reader.ReadUInt16();
        if ((presence & ~SupportedBits) != 0)
            throw new FormatException("Unsupported inventory proof payload fields.");

        var filter = new InventoryFilter(reader.ReadGuid(presence, AssetBit), reader.ReadGuid(presence, TerminalBit),
            reader.ReadGuid(presence, LocationBit), reader.ReadGuid(presence, PositionBit), reader.ReadSearch(presence));
        var asOf = (presence & AsOfBit) != 0 ? ProofWireTime.FromMicroseconds(reader.ReadInt64()) : (DateTimeOffset?)null;
        var request = new InventoryProofRequest(filter, asOf, (InventorySort)reader.ReadByte(), reader.ReadUInt16(),
            (InventoryDistinctField)reader.ReadByte());
        if (!reader.AtEnd)
            throw new FormatException("Unexpected bytes after the inventory proof payload.");
        Validate(request, operation, kind, scope);
        if ((request.Sort, request.PageSize, request.DistinctField) != CanonicalOptions(request, kind))
            throw new FormatException("Inactive inventory proof options must use their canonical values.");
        return request;
    }

    // Fixed v1 slots stay present. Count ignores sort and paging; neither supported kind uses distinct.
    private static (InventorySort Sort, int PageSize, InventoryDistinctField DistinctField) CanonicalOptions(
        InventoryProofRequest request, InventoryReadKind kind) => kind == InventoryReadKind.Count
        ? (InventorySort.DisplayNameAscending, 100, InventoryDistinctField.AssetDisplayName)
        : (request.Sort, request.PageSize, InventoryDistinctField.AssetDisplayName);

    private static ushort Presence(InventoryProofRequest request) => (ushort)(
        (request.Filter.AssetId.HasValue ? AssetBit : 0) |
        (request.Filter.TerminalId.HasValue ? TerminalBit : 0) |
        (request.Filter.LocationId.HasValue ? LocationBit : 0) |
        (request.Filter.PositionId.HasValue ? PositionBit : 0) |
        (request.Filter.Search is not null ? SearchBit : 0) |
        (request.AsOfUtc.HasValue ? AsOfBit : 0));

    private static void Validate(InventoryProofRequest? request, InventoryProofOperation operation,
        InventoryReadKind kind, InventoryProofScope scope)
    {
        scope.Validate(operation);
        if (request?.Filter is not { } filter || request.Cursor is not null || !InventoryProofOperation.Supports(kind))
            throw new FormatException("Unsupported inventory proof request.");
        if (filter.AssetId == Guid.Empty || filter.LocationId == Guid.Empty || filter.PositionId == Guid.Empty
            || (filter.TerminalId.HasValue && filter.TerminalId != scope.TerminalId))
            throw new FormatException("Invalid inventory proof filter identifier.");
        if (request.AsOfUtc.HasValue != (operation.AccessMode == AuthorityAccessMode.Historical))
            throw new FormatException("Inventory proof request time does not match the operation.");
        if (!Enum.IsDefined(request.Sort) || !Enum.IsDefined(request.DistinctField) || request.PageSize is < 1 or > 100)
            throw new FormatException("Invalid inventory proof request options.");
        if (filter.Search is { } search)
            ValidateSearch(search);
    }

    private static void ValidateSearch(string search)
    {
        try
        {
            if (search.Length > MaximumSearchBytes || search.Contains('\0') || Utf8.GetByteCount(search) > MaximumSearchBytes
                || !search.IsNormalized(NormalizationForm.FormC))
                throw new FormatException("Inventory proof search is not valid canonical text.");
        }
        catch (EncoderFallbackException)
        {
            throw new FormatException("Inventory proof search is not valid canonical text.");
        }
    }

    private static void WriteGuid(ref Span<byte> remaining, Guid? id)
    {
        if (id is not { } value)
            return;
        value.TryWriteBytes(remaining, bigEndian: true, out var written);
        remaining = remaining[written..];
    }

    private ref struct PayloadReader(ReadOnlySpan<byte> source)
    {
        private ReadOnlySpan<byte> remaining = source;

        internal bool AtEnd => remaining.IsEmpty;
        internal byte ReadByte() => Take(1)[0];
        internal ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        internal long ReadInt64() => BinaryPrimitives.ReadInt64BigEndian(Take(8));

        internal Guid? ReadGuid(ushort presence, ushort field) =>
            (presence & field) != 0 ? new Guid(Take(16), bigEndian: true) : null;

        internal string? ReadSearch(ushort presence)
        {
            if ((presence & SearchBit) == 0)
                return null;
            var length = ReadUInt16();
            if (length > MaximumSearchBytes)
                throw new FormatException("Inventory proof search exceeds the v1 limit.");
            try
            {
                return Utf8.GetString(Take(length));
            }
            catch (DecoderFallbackException)
            {
                throw new FormatException("Invalid inventory proof search encoding.");
            }
        }

        private ReadOnlySpan<byte> Take(int count)
        {
            if (remaining.Length < count)
                throw new FormatException("Truncated inventory proof payload.");
            var result = remaining[..count];
            remaining = remaining[count..];
            return result;
        }
    }
}
