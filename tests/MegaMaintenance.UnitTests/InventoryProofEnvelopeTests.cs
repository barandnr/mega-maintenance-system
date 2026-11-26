using System.Collections.Immutable;
using System.Globalization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;

namespace MegaMaintenance.UnitTests;

public sealed class InventoryProofEnvelopeTests
{
    // Independently specified synthetic fixture. Hex segments follow the v1 field order.
    private const string GoldenBodyHex =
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

    private const string DummyTagHex =
        "E0E1E2E3E4E5E6E7E8E9EAEBECEDEEEFF0F1F2F3F4F5F6F7F8F9FAFBFCFDFEFF";
    private const string GoldenWireHex = GoldenBodyHex + DummyTagHex;

    [Fact]
    public void EncodesTheEntireIndependentVersionOneBody()
    {
        var actual = InventoryProofEnvelopeCodec.EncodeBody(GoldenFields());

        Assert.Equal(235, actual.Length);
        Assert.Equal(Convert.FromHexString(GoldenBodyHex), actual);
    }

    [Fact]
    public void DecodesTheEntireIndependentWireVectorAsFieldsAndOpaqueTag()
    {
        var wire = Convert.FromHexString(GoldenWireHex);
        var expected = GoldenFields();
        var actual = InventoryProofEnvelopeCodec.DecodeBound(wire, expected);

        Assert.Equal(267, wire.Length);
        Assert.Equal(expected.Domain, actual.Fields.Domain);
        Assert.Equal(expected.Challenge, actual.Fields.Challenge);
        Assert.Equal(expected.AccountId, actual.Fields.AccountId);
        Assert.Equal(expected.SessionId, actual.Fields.SessionId);
        Assert.Equal(expected.Profile, actual.Fields.Profile);
        Assert.Equal(expected.Operation, actual.Fields.Operation);
        Assert.Equal(expected.Kind, actual.Fields.Kind);
        Assert.Equal(expected.Scope, actual.Fields.Scope);
        Assert.Equal(expected.RequestDigest.ToArray(), actual.Fields.RequestDigest.ToArray());
        Assert.Equal(Convert.FromHexString(DummyTagHex), actual.Tag.ToArray());
        Assert.Equal(Convert.FromHexString(GoldenBodyHex), InventoryProofEnvelopeCodec.EncodeBody(actual.Fields));
    }

    [Theory]
    [InlineData("tr-TR", "Europe/Istanbul")]
    [InlineData("ar-SA", "Pacific/Pago_Pago")]
    [InlineData("ne-NP", "Asia/Kathmandu")]
    public void CanonicalBytesAreInvariantUnderCultureAndTimeZone(string cultureName, string timeZoneId)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            var fields = GoldenFields();
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
            var localFields = fields with
            {
                Challenge = fields.Challenge with
                {
                    IssuedAtUtc = TimeZoneInfo.ConvertTime(fields.Challenge.IssuedAtUtc, timeZone),
                    ExpiresAtUtc = TimeZoneInfo.ConvertTime(fields.Challenge.ExpiresAtUtc, timeZone)
                }
            };

            Assert.Equal(Convert.FromHexString(GoldenBodyHex), InventoryProofEnvelopeCodec.EncodeBody(localFields));
            var decoded = InventoryProofEnvelopeCodec.DecodeBound(Convert.FromHexString(GoldenWireHex), localFields);
            Assert.Equal(TimeSpan.Zero, decoded.Fields.Challenge.IssuedAtUtc.Offset);
            Assert.Equal(TimeSpan.Zero, decoded.Fields.Challenge.ExpiresAtUtc.Offset);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(234)]
    [InlineData(235)]
    [InlineData(266)]
    [InlineData(268)]
    public void RejectsWireLengthOtherThan267Bytes(int length)
    {
        var wire = Convert.FromHexString(GoldenWireHex);
        Array.Resize(ref wire, length);

        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.Decode(wire));
    }

    [Theory]
    [InlineData(0, "58")] // magic
    [InlineData(7, "01")] // magic NUL
    [InlineData(8, "0002")] // protocol version
    [InlineData(10, "00000000000000000000000000000000")] // key identifier
    [InlineData(26, "00000000000000000000000000000000")] // audience
    [InlineData(42, "00000000000000000000000000000000")] // database epoch
    [InlineData(58, "00000000000000000000000000000000")] // executor
    [InlineData(74, "00000000")] // backend PID
    [InlineData(78, "0000000000000000")] // xid
    [InlineData(86, "0000000000000000")] // zero nonce
    [InlineData(86, "8000000000000000")] // signed nonce boundary
    [InlineData(86, "FFFFFFFFFFFFFFFF")] // negative nonce
    [InlineData(94, "00000000000000000000000000000000")] // account
    [InlineData(110, "00000000000000000000000000000000")] // session
    [InlineData(126, "0000")] // unset A2 profile
    [InlineData(126, "0002")] // unknown A2 profile
    [InlineData(128, "0000")] // unset operation
    [InlineData(128, "FFFF")] // unknown operation
    [InlineData(128, "0002")] // historical operation with current metadata
    [InlineData(128, "0003")] // personnel operation with customer scope
    [InlineData(130, "00000002")] // wrong policy version
    [InlineData(130, "FFFFFFFF")] // unsigned policy upper boundary
    [InlineData(134, "0002")] // wrong projection
    [InlineData(134, "FFFF")] // unknown projection
    [InlineData(136, "02")] // wrong access mode
    [InlineData(136, "FF")] // unknown access mode
    [InlineData(137, "01")] // detail is outside List/Count
    [InlineData(137, "FF")] // unknown read kind
    [InlineData(138, "00000000000000000000000000000000")] // terminal
    [InlineData(154, "00")] // nonzero UUID slots with clear bits
    [InlineData(154, "01")] // partial customer scope with nonzero absent association
    [InlineData(154, "02")] // partial customer scope with nonzero absent organization
    [InlineData(154, "83")] // reserved presence bit
    [InlineData(155, "00000000000000000000000000000000")] // zero present organization
    [InlineData(171, "00000000000000000000000000000000")] // zero present association
    [InlineData(219, "7FFFFFFFFFFFFFFF")] // unrepresentable issued timestamp
    [InlineData(219, "8000000000000000")] // signed timestamp underflow
    [InlineData(227, "7FFFFFFFFFFFFFFF")] // unrepresentable expiry timestamp
    [InlineData(234, "01")] // five seconds plus one microsecond
    [InlineData(227, "000649E38BBD8DFF")] // five seconds minus one microsecond
    [InlineData(227, "000649E38B7142C0")] // issued equals expiry
    [InlineData(227, "000649E38B7142BF")] // expiry precedes issuance
    public void RejectsStructurallyInvalidWireFields(int offset, string invalidHex)
    {
        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.Decode(MutatedWire(offset, invalidHex)));
    }

    [Theory]
    [InlineData(10, "33221100554477468899AABBCCDDEEFF")] // .NET mixed-endian key UUID
    [InlineData(26, "FF")] // different audience
    [InlineData(42, "FF")] // different database epoch
    [InlineData(58, "FF")] // different executor
    [InlineData(77, "66")] // different backend PID
    [InlineData(85, "EE")] // different xid
    [InlineData(86, "7FFFFFFFFFFFFFFF")] // different positive nonce
    [InlineData(94, "FF")] // different account
    [InlineData(110, "FF")] // different session
    [InlineData(137, "03")] // different supported kind
    [InlineData(138, "FF")] // different terminal
    [InlineData(155, "FF")] // different organization
    [InlineData(171, "FF")] // different association
    [InlineData(187, "FF")] // different request digest
    [InlineData(219, "000649E38B7142C1000649E38BBD8E01")] // different valid five-second interval
    public void BindingRejectsStructurallyValidFieldsThatDifferFromExpectedMetadata(int offset, string replacement)
    {
        var wire = MutatedWire(offset, replacement);

        _ = InventoryProofEnvelopeCodec.Decode(wire);
        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.DecodeBound(wire, GoldenFields()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    [InlineData(33)]
    public void EncodingRejectsDigestOfAnyWidthOtherThan32(int length)
    {
        var fields = GoldenFields() with { RequestDigest = ImmutableArray.CreateRange(new byte[length]) };

        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void EncodingRejectsDefaultDigest()
    {
        var fields = GoldenFields() with { RequestDigest = default };

        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void EncodingRejectsSubMicrosecondPrecision()
    {
        var fields = GoldenFields();
        fields = fields with
        {
            Challenge = fields.Challenge with
            {
                IssuedAtUtc = fields.Challenge.IssuedAtUtc.AddTicks(1),
                ExpiresAtUtc = fields.Challenge.ExpiresAtUtc.AddTicks(1)
            }
        };

        Assert.Throws<FormatException>(() => InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void AcceptsMaximumDefinedIntegerWidthsAndPreEpochTimestamps()
    {
        var fields = GoldenFields();
        var issued = DateTimeOffset.UnixEpoch.AddMicroseconds(-5_000_001);
        fields = fields with
        {
            Challenge = new InventoryProofChallenge(
                uint.MaxValue, ulong.MaxValue, long.MaxValue, issued, DateTimeOffset.UnixEpoch.AddMicroseconds(-1))
        };
        var wire = MutatedWire(74, "FFFFFFFFFFFFFFFFFFFFFFFF7FFFFFFFFFFFFFFF");
        Convert.FromHexString("FFFFFFFFFFB3B4BFFFFFFFFFFFFFFFFF").CopyTo(wire, 219);

        var decoded = InventoryProofEnvelopeCodec.DecodeBound(wire, fields);

        Assert.Equal(fields.Challenge, decoded.Fields.Challenge);
        Assert.Equal(wire[..235], InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void PersonnelScopeUsesClearPresenceAndZeroOptionalSlots()
    {
        var fields = GoldenFields();
        fields = fields with
        {
            Operation = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelCurrent),
            Scope = new InventoryProofScope(fields.Scope.TerminalId, null, null)
        };
        var wire = MutatedWire(128, "0003");
        Array.Clear(wire, 154, 33);

        var decoded = InventoryProofEnvelopeCodec.DecodeBound(wire, fields);

        Assert.Equal(fields.Scope, decoded.Fields.Scope);
        Assert.Equal(wire[..235], InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void HistoricalCountUsesTheHistoricalOperationProjectionAndMode()
    {
        var fields = GoldenFields() with
        {
            Operation = InventoryProofOperation.Read(InventoryProofOperationCode.CustomerHistorical),
            Kind = InventoryReadKind.Count
        };
        var wire = MutatedWire(128, "00020000000100020203");

        var decoded = InventoryProofEnvelopeCodec.DecodeBound(wire, fields);

        Assert.Equal(fields.Operation, decoded.Fields.Operation);
        Assert.Equal(InventoryReadKind.Count, decoded.Fields.Kind);
        Assert.Equal(wire[..235], InventoryProofEnvelopeCodec.EncodeBody(fields));
    }

    [Fact]
    public void ArbitraryTagIsReturnedAsOpaqueData()
    {
        var wire = Convert.FromHexString(GoldenWireHex);
        Array.Clear(wire, 235, 32);
        var decoded = InventoryProofEnvelopeCodec.DecodeBound(wire, GoldenFields());
        wire[235] = 0xFF;

        Assert.Equal(new byte[32], decoded.Tag.ToArray());
        Assert.Equal(
            Convert.FromHexString(GoldenBodyHex),
            InventoryProofEnvelopeCodec.EncodeBody(decoded.Fields));
    }

    private static byte[] MutatedWire(int offset, string replacement)
    {
        var wire = Convert.FromHexString(GoldenWireHex);
        Convert.FromHexString(replacement).CopyTo(wire, offset);
        return wire;
    }

    private static InventoryProofEnvelope GoldenFields()
    {
        var issued = new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero).AddTicks(1_234_560);
        return new InventoryProofEnvelope(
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
            ImmutableArray.CreateRange(Convert.FromHexString(InventoryProofPayloadTests.ListDigestHex)));
    }
}
