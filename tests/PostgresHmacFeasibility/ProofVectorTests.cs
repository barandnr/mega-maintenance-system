using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using Npgsql;
using NpgsqlTypes;

namespace PostgresHmacFeasibility;

internal static class ProofVectorTests
{
    // Frozen TEST-ONLY C1-C.3a.1 vector. The independent body and expected HMAC are not encoded at test time.
    private const string GoldenBody =
        "4D454741413250000001" +
        "00112233445546778899AABBCCDDEEFF" +
        "10213243546548798A9BACBDCEDFE0F1" +
        "203142536475498A8B9CADBECFD0E1F2" +
        "3041526374854A9B8C9DAEBFC0D1E2F3" +
        "81234567F123456789ABCDEF0123456789ABCDEF" +
        "4051627384954BAC8D9EAFB0C1D2E3F4" +
        "5061728394A54CBD8E9FA0B1C2D3E4F5" +
        "000100010000000100010102" +
        "60718293A4B54DCE8FA0B1C2D3E4F506" +
        "03" +
        "708192A3B4C54EDF80A1B2C3D4E5F607" +
        "8091A2B3C4D54FE081A2B3C4D5E6F708" +
        "34861E54818562B6A668FA0EF179A5E6645C175E2626A67821D122D0442F69A6" +
        "000649E38B7142C0000649E38BBD8E00";
    private const string GoldenTag = "6B856B18A84D108D6C98618C1D23B1F4C07FD72EEF8D228A3825D83398C801CF";
    private const string ListPayload = "0001001100112233445566778899AABBCCDDEEFF0002C3A903006401";
    private const string CountPayload = "0001002E0123456789ABCDEF0123456789ABCDEF102132435465768798A9BACBDCEDFE0FFEDCBA9876543210FEDCBA987654321000062A99BA0E424003006401";
    private const string ListDigest = "34861E54818562B6A668FA0EF179A5E6645C175E2626A67821D122D0442F69A6";
    private const string CountDigest = "AD32CDA3BB317B24BF9F57BF3DD992845D517AC12A23690DE64EEF06689C3984";

    internal static int Run(NpgsqlConnection connection, byte[] key, byte[] wrongKey)
    {
        var body = Convert.FromHexString(GoldenBody);
        var expected = GoldenFields();
        Checks.Require(body.Length == 235 && body.AsSpan().SequenceEqual(InventoryProofEnvelopeCodec.EncodeBody(expected)),
            "Golden body differs from the v1 encoder.");

        // Sequential bytes 00..1F are public synthetic fixture material, never a runtime key.
        var fixtureKey = Enumerable.Range(0, 32).Select(static value => (byte)value).ToArray();
        var fixtureTag = ComputeBoth(connection, body, fixtureKey);
        Checks.Require(Matches(fixtureTag, Convert.FromHexString(GoldenTag)), "Independent golden HMAC mismatch.");
        _ = InventoryProofEnvelopeCodec.DecodeBound([.. body, .. fixtureTag], expected);
        var tag = ComputeBoth(connection, body, key);
        Checks.Require(!Matches(tag, fixtureTag), "Runtime and TEST-ONLY key cases must differ.");
        Checks.Require(!Matches(tag, ComputeBoth(connection, body, wrongKey)), "Incorrect key accepted.");
        var mutatedTag = (byte[])tag.Clone();
        mutatedTag[^1] ^= 1;
        Checks.Require(!Matches(tag, mutatedTag), "Incorrect tag accepted by .NET test comparison.");
        var passed = 5;

        (string Label, int Offset, byte Mask, bool StructurallyValid)[] fieldChanges =
        [
            ("kid", 25, 1, true),
            ("audience", 41, 1, true),
            ("epoch", 57, 1, true),
            ("executor", 73, 1, true),
            ("backend PID", 77, 1, true),
            ("xid", 85, 1, true),
            ("nonce", 93, 1, true),
            ("account ID", 109, 1, true),
            ("session ID", 125, 1, true),
            ("profile", 127, 2, false),
            ("operation code", 129, 2, false),
            ("policy version", 133, 2, false),
            ("projection", 135, 2, false),
            ("access mode", 136, 2, false),
            ("read kind", 137, 1, true),
            ("payload digest", 218, 1, true),
            ("expiry interval", 234, 1, false),
            ("protocol version", 9, 2, false),
            ("reserved scope bits", 154, 0x80, false)
        ];
        foreach (var (label, offset, mask, structurallyValid) in fieldChanges)
        {
            var changedBody = (byte[])body.Clone();
            changedBody[offset] ^= mask;
            var changedTag = ComputeBoth(connection, changedBody, key);
            Checks.Require(!Matches(tag, changedTag), $"Single-bit change did not alter the MAC: {label}.");
            byte[] wire = [.. changedBody, .. changedTag];
            if (structurallyValid)
                _ = InventoryProofEnvelopeCodec.Decode(wire);
            else
                Checks.FormatRejected(() => InventoryProofEnvelopeCodec.Decode(wire),
                    $"Invalid wire structure accepted: {label}.");
            Checks.FormatRejected(() => InventoryProofEnvelopeCodec.DecodeBound(wire, expected),
                $"Valid test MAC with mismatched fields accepted: {label}.");
            passed++;
        }

        var wrongEndian = (byte[])body.Clone();
        expected.Domain.KeyId.TryWriteBytes(wrongEndian.AsSpan(10, 16));
        byte[] mixedEndianWire = [.. wrongEndian, .. ComputeBoth(connection, wrongEndian, key)];
        _ = InventoryProofEnvelopeCodec.Decode(mixedEndianWire);
        Checks.FormatRejected(() => InventoryProofEnvelopeCodec.DecodeBound(mixedEndianWire, expected),
            "Mixed-endian key identifier accepted by bound decoder.");
        byte[] originalWire = [.. body, .. tag];
        Checks.FormatRejected(() => InventoryProofEnvelopeCodec.Decode(originalWire.AsSpan(0, originalWire.Length - 1)),
            "Short wire accepted.");
        Checks.FormatRejected(() => InventoryProofEnvelopeCodec.Decode([.. originalWire, 0]), "Long wire accepted.");

        CheckTime(connection, expected, body, originalWire);
        return passed + 6 + CheckPayloads(connection, expected);
    }

    private static byte[] ComputeBoth(NpgsqlConnection connection, byte[] body, byte[] key)
    {
        using var command = new NpgsqlCommand("SELECT c3a2a_crypto.hmac($1, $2, 'sha256')", connection);
        command.Parameters.Add(new NpgsqlParameter<byte[]> { NpgsqlDbType = NpgsqlDbType.Bytea, TypedValue = body });
        command.Parameters.Add(new NpgsqlParameter<byte[]> { NpgsqlDbType = NpgsqlDbType.Bytea, TypedValue = key });
        var postgresTag = (byte[]?)command.ExecuteScalar() ?? [];
        var dotnetTag = HMACSHA256.HashData(key, body);
        Checks.Require(Matches(dotnetTag, postgresTag), ".NET and pgcrypto MAC bytes differ.");
        return dotnetTag;
    }

    private static bool Matches(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        first.Length == 32 && second.Length == 32 && CryptographicOperations.FixedTimeEquals(first, second);

    private static void CheckTime(NpgsqlConnection connection, InventoryProofEnvelope expected, byte[] body, byte[] wire)
    {
        var challenge = expected.Challenge;
        using var command = new NpgsqlCommand("""
            SELECT (extract(epoch FROM $1::timestamptz) * 1000000)::bigint
            """, connection);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset>
        {
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
            TypedValue = challenge.IssuedAtUtc
        });
        Checks.Require((long?)command.ExecuteScalar() == BinaryPrimitives.ReadInt64BigEndian(body.AsSpan(219, 8))
            && challenge.IssuedAtUtc.Offset == TimeSpan.Zero, "UTC microsecond vector differs in PostgreSQL.");
        Checks.FormatRejected(() => InventoryProofEnvelopeCodec.EncodeBody(expected with
        {
            Challenge = challenge with
            {
                IssuedAtUtc = challenge.IssuedAtUtc.AddTicks(1),
                ExpiresAtUtc = challenge.ExpiresAtUtc.AddTicks(1)
            }
        }), "Sub-microsecond input was accepted.");
        var now = challenge.ExpiresAtUtc.AddTicks(10);
        var fresh = expected with { Challenge = challenge with { IssuedAtUtc = now, ExpiresAtUtc = now.AddSeconds(5) } };
        Checks.Require(InventoryProofEnvelopeCodec.Decode(wire).Fields.Challenge.ExpiresAtUtc < now,
            "Expired test vector must remain structurally decodable.");
        Checks.FormatRejected(() => InventoryProofEnvelopeCodec.DecodeBound(wire, fresh),
            "Expired golden proof matched independently bound fresh timing.");
    }

    private static int CheckPayloads(NpgsqlConnection connection, InventoryProofEnvelope expected)
    {
        var historical = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelHistorical);
        var historicalScope = new InventoryProofScope(Guid.Parse("01234567-89ab-cdef-0123-456789abcdef"));
        var list = Convert.FromHexString(ListPayload);
        var count = Convert.FromHexString(CountPayload);
        _ = InventoryProofPayloadCodec.Decode(list, expected.Operation, InventoryReadKind.List, expected.Scope);
        _ = InventoryProofPayloadCodec.Decode(count, historical, InventoryReadKind.Count, historicalScope);
        CheckDigest(connection, list, Convert.FromHexString(ListDigest));
        CheckDigest(connection, count, Convert.FromHexString(CountDigest));

        var changedList = (byte[])list.Clone();
        changedList[23] ^= 1; // Change the last UTF-8 byte of the present search value.
        _ = InventoryProofPayloadCodec.Decode(changedList, expected.Operation, InventoryReadKind.List, expected.Scope);
        var changedDigest = SHA256.HashData(changedList);
        CheckDigest(connection, changedList, changedDigest);
        Checks.Require(!Matches(changedDigest, expected.RequestDigest.AsSpan()), "Different canonical payload matched envelope digest.");

        byte[][] badLists =
        [
            Convert.FromHexString("000100100002C32803006401"), // invalid UTF-8
            Convert.FromHexString("00010010000365CC8103006401"), // non-NFC
            [.. list, 0], // trailing data
            Convert.FromHexString("0001000003000001") // invalid page size
        ];
        foreach (var payload in badLists)
            Checks.FormatRejected(() => InventoryProofPayloadCodec.Decode(payload, expected.Operation, InventoryReadKind.List, expected.Scope),
                "Invalid List canonical form accepted.");

        count[^4] = 1; // Count's inactive sort slot must retain the canonical default.
        Checks.FormatRejected(() => InventoryProofPayloadCodec.Decode(count, historical, InventoryReadKind.Count, historicalScope),
            "Invalid Count canonical form accepted.");
        return 8;
    }

    private static void CheckDigest(NpgsqlConnection connection, byte[] payload, byte[] expected)
    {
        using var command = new NpgsqlCommand("SELECT c3a2a_crypto.digest($1, 'sha256')", connection);
        command.Parameters.Add(new NpgsqlParameter<byte[]> { NpgsqlDbType = NpgsqlDbType.Bytea, TypedValue = payload });
        Checks.Require(command.ExecuteScalar() is byte[] digest && Matches(digest, expected)
            && Matches(SHA256.HashData(payload), expected), "Cross-language payload digest mismatch.");
    }

    private static InventoryProofEnvelope GoldenFields()
    {
        var issued = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1_234_560);
        return new(
            new InventoryProofDomain(
                new Guid("00112233-4455-4677-8899-aabbccddeeff"),
                new Guid("10213243-5465-4879-8a9b-acbdcedfe0f1"),
                new Guid("20314253-6475-498a-8b9c-adbecfd0e1f2"),
                new Guid("30415263-7485-4a9b-8c9d-aebfc0d1e2f3")),
            new InventoryProofChallenge(0x8123_4567, 0xF123_4567_89AB_CDEF, 0x0123_4567_89AB_CDEF, issued, issued.AddSeconds(5)),
            new Guid("40516273-8495-4bac-8d9e-afb0c1d2e3f4"),
            new Guid("50617283-94a5-4cbd-8e9f-a0b1c2d3e4f5"),
            A2ValidationProfile.HttpsMegaSession,
            InventoryProofOperation.Read(InventoryProofOperationCode.CustomerCurrent),
            InventoryReadKind.List,
            new InventoryProofScope(
                new Guid("60718293-a4b5-4dce-8fa0-b1c2d3e4f506"),
                new Guid("708192a3-b4c5-4edf-80a1-b2c3d4e5f607"),
                new Guid("8091a2b3-c4d5-4fe0-81a2-b3c4d5e6f708")),
            ImmutableArray.CreateRange(Convert.FromHexString(ListDigest)));
    }
}
