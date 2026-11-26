using System.Buffers.Binary;
using System.Collections.Immutable;

namespace MegaMaintenance.Application.Authorization.Proof;

internal enum A2ValidationProfile : ushort { HttpsMegaSession = 1 }

internal readonly record struct InventoryProofDomain(
    Guid KeyId, Guid Audience, Guid DatabaseEpoch, Guid ExecutorId);

internal readonly record struct InventoryProofChallenge(
    uint BackendPid, ulong TransactionId, long Nonce, DateTimeOffset IssuedAtUtc, DateTimeOffset ExpiresAtUtc);

internal sealed record InventoryProofEnvelope(
    InventoryProofDomain Domain,
    InventoryProofChallenge Challenge,
    Guid AccountId,
    Guid SessionId,
    A2ValidationProfile Profile,
    InventoryProofOperation Operation,
    InventoryReadKind Kind,
    InventoryProofScope Scope,
    ImmutableArray<byte> RequestDigest);

/// <summary>Structurally parsed fields and opaque tag bytes.</summary>
internal sealed record DecodedInventoryProofEnvelope(InventoryProofEnvelope Fields, ImmutableArray<byte> Tag);

internal static class InventoryProofEnvelopeCodec
{
    internal const int BodyLength = 235;
    internal const int TagLength = 32;
    internal const long LifetimeMicroseconds = 5_000_000;

    private const ushort Version = 1;
    private const int WireLength = BodyLength + TagLength;
    private const int DigestLength = 32;
    private const int UuidLength = 16;
    private const byte OrganizationPresent = 0b01;
    private const byte AssociationPresent = 0b10;

    // Version one offsets from AUTHORIZATION_C1_C3A_TRUSTED_A2_SIGNER_DESIGN.md §5.
    private const int VersionOffset = 8;
    private const int KeyIdOffset = 10;
    private const int AudienceOffset = 26;
    private const int DatabaseEpochOffset = 42;
    private const int ExecutorIdOffset = 58;
    private const int BackendPidOffset = 74;
    private const int TransactionIdOffset = 78;
    private const int NonceOffset = 86;
    private const int AccountIdOffset = 94;
    private const int SessionIdOffset = 110;
    private const int ProfileOffset = 126;
    private const int OperationOffset = 128;
    private const int PolicyVersionOffset = 130;
    private const int ProjectionOffset = 134;
    private const int AccessModeOffset = 136;
    private const int ReadKindOffset = 137;
    private const int TerminalIdOffset = 138;
    private const int PresenceOffset = 154;
    private const int OrganizationIdOffset = 155;
    private const int AssociationIdOffset = 171;
    private const int DigestOffset = 187;
    private const int IssuedAtOffset = 219;
    private const int ExpiresAtOffset = 227;

    private static ReadOnlySpan<byte> Magic => "MEGAA2P\0"u8;

    internal static byte[] EncodeBody(InventoryProofEnvelope fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var issuedAt = ProofWireTime.ToMicroseconds(fields.Challenge.IssuedAtUtc);
        var expiresAt = ProofWireTime.ToMicroseconds(fields.Challenge.ExpiresAtUtc);
        ValidateFields(fields, issuedAt, expiresAt);

        var bytes = new byte[BodyLength];
        var body = bytes.AsSpan();
        Magic.CopyTo(body);
        BinaryPrimitives.WriteUInt16BigEndian(body[VersionOffset..], Version);
        WriteUuid(body, KeyIdOffset, fields.Domain.KeyId);
        WriteUuid(body, AudienceOffset, fields.Domain.Audience);
        WriteUuid(body, DatabaseEpochOffset, fields.Domain.DatabaseEpoch);
        WriteUuid(body, ExecutorIdOffset, fields.Domain.ExecutorId);
        BinaryPrimitives.WriteUInt32BigEndian(body[BackendPidOffset..], fields.Challenge.BackendPid);
        BinaryPrimitives.WriteUInt64BigEndian(body[TransactionIdOffset..], fields.Challenge.TransactionId);
        BinaryPrimitives.WriteInt64BigEndian(body[NonceOffset..], fields.Challenge.Nonce);
        WriteUuid(body, AccountIdOffset, fields.AccountId);
        WriteUuid(body, SessionIdOffset, fields.SessionId);
        BinaryPrimitives.WriteUInt16BigEndian(body[ProfileOffset..], (ushort)fields.Profile);
        BinaryPrimitives.WriteUInt16BigEndian(body[OperationOffset..], (ushort)fields.Operation.Code);
        BinaryPrimitives.WriteUInt32BigEndian(body[PolicyVersionOffset..], fields.Operation.PolicyVersion);
        BinaryPrimitives.WriteUInt16BigEndian(body[ProjectionOffset..], (ushort)fields.Operation.Projection);
        body[AccessModeOffset] = (byte)fields.Operation.AccessMode;
        body[ReadKindOffset] = (byte)fields.Kind;
        WriteUuid(body, TerminalIdOffset, fields.Scope.TerminalId);
        body[PresenceOffset] = (byte)((fields.Scope.OrganizationId.HasValue ? OrganizationPresent : 0) |
            (fields.Scope.AssociationId.HasValue ? AssociationPresent : 0));
        WriteUuid(body, OrganizationIdOffset, fields.Scope.OrganizationId.GetValueOrDefault());
        WriteUuid(body, AssociationIdOffset, fields.Scope.AssociationId.GetValueOrDefault());
        fields.RequestDigest.AsSpan().CopyTo(body.Slice(DigestOffset, DigestLength));
        BinaryPrimitives.WriteInt64BigEndian(body[IssuedAtOffset..], issuedAt);
        BinaryPrimitives.WriteInt64BigEndian(body[ExpiresAtOffset..], expiresAt);
        return bytes;
    }

    internal static DecodedInventoryProofEnvelope Decode(ReadOnlySpan<byte> wire)
    {
        if (wire.Length != WireLength)
            throw new FormatException("Invalid inventory proof envelope length.");

        var body = wire[..BodyLength];
        if (!body[..VersionOffset].SequenceEqual(Magic) ||
            BinaryPrimitives.ReadUInt16BigEndian(body[VersionOffset..]) != Version)
            throw new FormatException("Unsupported inventory proof envelope header.");

        var operation = InventoryProofOperation.Read(
            (InventoryProofOperationCode)BinaryPrimitives.ReadUInt16BigEndian(body[OperationOffset..]));
        if (BinaryPrimitives.ReadUInt32BigEndian(body[PolicyVersionOffset..]) != operation.PolicyVersion ||
            BinaryPrimitives.ReadUInt16BigEndian(body[ProjectionOffset..]) != (ushort)operation.Projection ||
            body[AccessModeOffset] != (byte)operation.AccessMode)
            throw new FormatException("Inventory proof operation metadata does not match the static policy.");

        var presence = body[PresenceOffset];
        if ((presence & ~(OrganizationPresent | AssociationPresent)) != 0)
            throw new FormatException("Unknown inventory proof scope presence bit.");

        var issuedAt = BinaryPrimitives.ReadInt64BigEndian(body[IssuedAtOffset..]);
        var expiresAt = BinaryPrimitives.ReadInt64BigEndian(body[ExpiresAtOffset..]);
        var fields = new InventoryProofEnvelope(
            new InventoryProofDomain(
                ReadUuid(body, KeyIdOffset), ReadUuid(body, AudienceOffset), ReadUuid(body, DatabaseEpochOffset),
                ReadUuid(body, ExecutorIdOffset)),
            new InventoryProofChallenge(
                BinaryPrimitives.ReadUInt32BigEndian(body[BackendPidOffset..]),
                BinaryPrimitives.ReadUInt64BigEndian(body[TransactionIdOffset..]),
                BinaryPrimitives.ReadInt64BigEndian(body[NonceOffset..]),
                ProofWireTime.FromMicroseconds(issuedAt),
                ProofWireTime.FromMicroseconds(expiresAt)),
            ReadUuid(body, AccountIdOffset),
            ReadUuid(body, SessionIdOffset),
            (A2ValidationProfile)BinaryPrimitives.ReadUInt16BigEndian(body[ProfileOffset..]),
            operation,
            (InventoryReadKind)body[ReadKindOffset],
            new InventoryProofScope(
                ReadUuid(body, TerminalIdOffset),
                ReadOptionalUuid(body, OrganizationIdOffset, (presence & OrganizationPresent) != 0),
                ReadOptionalUuid(body, AssociationIdOffset, (presence & AssociationPresent) != 0)),
            ImmutableArray.Create(body.Slice(DigestOffset, DigestLength)));

        ValidateFields(fields, issuedAt, expiresAt);
        return new DecodedInventoryProofEnvelope(fields, ImmutableArray.Create(wire[BodyLength..]));
    }

    /// <summary>Checks the parsed body against independently supplied expected fields.</summary>
    internal static DecodedInventoryProofEnvelope DecodeBound(ReadOnlySpan<byte> wire, InventoryProofEnvelope expected)
    {
        var decoded = Decode(wire);
        if (!wire[..BodyLength].SequenceEqual(EncodeBody(expected)))
            throw new FormatException("Inventory proof envelope differs from the expected fields.");

        return decoded;
    }

    private static void ValidateFields(InventoryProofEnvelope fields, long issuedAt, long expiresAt)
    {
        var domain = fields.Domain;
        if (domain.KeyId == Guid.Empty || domain.Audience == Guid.Empty ||
            domain.DatabaseEpoch == Guid.Empty || domain.ExecutorId == Guid.Empty)
            throw new FormatException("Inventory proof domain requires nonzero identifiers.");

        if (fields.Challenge.BackendPid == 0 || fields.Challenge.TransactionId == 0 || fields.Challenge.Nonce <= 0)
            throw new FormatException("Inventory proof challenge requires a positive PID, transaction ID and nonce.");

        if (expiresAt - issuedAt != LifetimeMicroseconds)
            throw new FormatException("Inventory proof expiry must be five seconds after issuance.");

        if (fields.AccountId == Guid.Empty || fields.SessionId == Guid.Empty ||
            fields.Profile != A2ValidationProfile.HttpsMegaSession)
            throw new FormatException("Invalid inventory proof actor fields.");

        if (fields.Operation is null || !InventoryProofOperation.Supports(fields.Kind))
            throw new FormatException("Unsupported inventory proof read operation.");

        fields.Scope.Validate(fields.Operation);
        if (fields.RequestDigest.IsDefault || fields.RequestDigest.Length != DigestLength)
            throw new FormatException("Invalid inventory proof request digest length.");
    }

    private static Guid ReadUuid(ReadOnlySpan<byte> body, int offset) =>
        new(body.Slice(offset, UuidLength), bigEndian: true);

    private static void WriteUuid(Span<byte> body, int offset, Guid value) =>
        value.TryWriteBytes(body.Slice(offset, UuidLength), bigEndian: true, out _);

    private static Guid? ReadOptionalUuid(ReadOnlySpan<byte> body, int offset, bool present)
    {
        var id = ReadUuid(body, offset);
        if (present ? id == Guid.Empty : id != Guid.Empty)
            throw new FormatException("Invalid optional inventory proof scope identifier.");

        return present ? id : null;
    }
}
