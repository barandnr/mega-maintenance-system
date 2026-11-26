using System.Globalization;
using System.Security.Cryptography;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;

namespace MegaMaintenance.UnitTests;

public sealed class InventoryProofPayloadTests
{
    internal const string ListHex = "0001001100112233445566778899AABBCCDDEEFF0002C3A903006401";
    internal const string ListDigestHex = "34861E54818562B6A668FA0EF179A5E6645C175E2626A67821D122D0442F69A6";
    internal const string CountHex = "0001002E0123456789ABCDEF0123456789ABCDEF102132435465768798A9BACBDCEDFE0FFEDCBA9876543210FEDCBA987654321000062A99BA0E424003006401";
    internal const string CountDigestHex = "AD32CDA3BB317B24BF9F57BF3DD992845D517AC12A23690DE64EEF06689C3984";
    private static readonly Guid Terminal = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");
    private static readonly Guid Asset = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");
    private static readonly InventoryProofScope PersonnelScope = new(Terminal);
    private static readonly DateTimeOffset Snapshot = DateTimeOffset.UnixEpoch.AddTicks(17_356_896_001_234_560);
    private static readonly InventoryProofOperation Current = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelCurrent);
    private static readonly InventoryProofOperation Historical = InventoryProofOperation.Read(InventoryProofOperationCode.PersonnelHistorical);

    [Theory]
    [InlineData("tr-TR", 3)]
    [InlineData("ar-SA", -7)]
    public void GoldenPayloadsAndDigestsAreIndependentOfCultureAndUtcOffset(string culture, int offsetHours)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            AssertGolden(new(new(AssetId: Asset, Search: "\u00E9")), Current, InventoryReadKind.List, ListHex, ListDigestHex);
            AssertGolden(new(new(TerminalId: Terminal, LocationId: Guid.Parse("10213243-5465-7687-98a9-bacbdcedfe0f"),
                PositionId: Guid.Parse("fedcba98-7654-3210-fedc-ba9876543210")), Snapshot.ToOffset(TimeSpan.FromHours(offsetHours))),
                Historical, InventoryReadKind.Count, CountHex, CountDigestHex);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(1, "customer.inventory.read", AccountKind.Customer, AuthorityAccessMode.Current)]
    [InlineData(2, "customer.inventory.history.read", AccountKind.Customer, AuthorityAccessMode.Historical)]
    [InlineData(3, "personnel.inventory.read", AccountKind.MegaPersonnel, AuthorityAccessMode.Current)]
    [InlineData(4, "personnel.inventory.history.read", AccountKind.MegaPersonnel, AuthorityAccessMode.Historical)]
    public void CodesMapToExistingStaticEligibility(int code, string key, AccountKind accountKind, AuthorityAccessMode mode)
    {
        var staticPolicy = Assert.IsType<AuthorityOperation>(StaticAuthorityPolicy.Find(key));
        var operation = InventoryProofOperation.Read((InventoryProofOperationCode)code);
        Assert.Equal(key, operation.Key);
        Assert.Equal(accountKind, operation.AccountKind);
        Assert.Equal(mode, operation.AccessMode);
        Assert.Equal((uint)StaticAuthorityPolicy.Version, operation.PolicyVersion);
        Assert.Equal((int)staticPolicy.Projection, (int)operation.Projection);
    }

    [Fact]
    public void UnknownOperationAndContradictoryMetadataAreRejected()
    {
        Assert.Throws<FormatException>(() => InventoryProofOperation.Read((InventoryProofOperationCode)5));
        Assert.Throws<FormatException>(() => Encode(new(new()), kind: InventoryReadKind.Page));
        Assert.Throws<FormatException>(() => Encode(new(new()), kind: (InventoryReadKind)255));
        Assert.Throws<FormatException>(() => Encode(new(new()), Historical));
        Assert.Throws<FormatException>(() => Encode(new(new(), Snapshot)));
        Assert.Throws<FormatException>(() => Encode(new(new(), Snapshot.AddTicks(1)), Historical));
        Assert.Throws<FormatException>(() => Encode(new(new(TerminalId: Asset))));
        Assert.Throws<FormatException>(() => Encode(new(new(AssetId: Guid.Empty))));
        Assert.Throws<FormatException>(() => Encode(new(null!)));
        Assert.Throws<FormatException>(() => Encode(new(new()), scope: new(Guid.Empty)));
        Assert.Throws<FormatException>(() => Encode(new(new()), scope: new(Terminal, Asset, Asset)));
        var customer = InventoryProofOperation.Read(InventoryProofOperationCode.CustomerCurrent);
        Assert.Throws<FormatException>(() => Encode(new(new()), customer));
        Assert.Throws<FormatException>(() => Encode(new(new()), customer, scope: new(Terminal, Asset)));
        Assert.Throws<FormatException>(() => Encode(new(new()), customer, scope: new(Terminal, Asset, Guid.Empty)));
        Assert.NotEmpty(Encode(new(new()), customer, scope: new(Terminal, Asset, Terminal)));
    }

    [Theory]
    [InlineData("\u0065\u0301")]
    [InlineData("a\0b")]
    public void TextThatIsNotCanonicalIsRejected(string search) =>
        Assert.Throws<FormatException>(() => Encode(new(new(Search: search))));

    [Fact]
    public void SearchUsesStrictUtf8AndByteBound()
    {
        Assert.NotEmpty(Encode(new(new(Search: new string('\u00E9', 128)))));
        Assert.Throws<FormatException>(() => Encode(new(new(Search: new string('\u00E9', 129)))));
        Assert.Throws<FormatException>(() => Encode(new(new(Search: new string((char)0xD800, 1)))));
        var invalid = Convert.FromHexString("000100100002C32803006401");
        Assert.Throws<FormatException>(() => Decode(invalid));
        Assert.Throws<FormatException>(() => Decode(Convert.FromHexString("000100100101")));
    }

    [Fact]
    public void AbsentTextUsesClearBitAndPresentEmptyTextHasAZeroLengthPrefix()
    {
        Assert.Equal("0001000003006401", Convert.ToHexString(Encode(new(new()))));
        Assert.Equal("00010010000003006401", Convert.ToHexString(Encode(new(new(Search: string.Empty)))));
        Assert.Null(Decode(Convert.FromHexString("0001000003006401")).Filter.Search);
        Assert.Equal(string.Empty, Decode(Convert.FromHexString("00010010000003006401")).Filter.Search);
        // A present UUID slot cannot encode typed null or a default identifier.
        Assert.Throws<FormatException>(() => Decode(Convert.FromHexString("000100010000000000000000000000000000000003006401")));
    }

    [Fact]
    public void InactiveOptionsDoNotProduceAlternativeCanonicalRequests()
    {
        var request = new InventoryProofRequest(new());
        var alternate = request with { Sort = InventorySort.AssetIdDescending, PageSize = 7, DistinctField = InventoryDistinctField.PositionTagNumber };
        var count = Encode(request, kind: InventoryReadKind.Count);
        Assert.Equal(count, Encode(alternate, kind: InventoryReadKind.Count));
        Assert.Equal(request, InventoryProofPayloadCodec.Decode(count, Current, InventoryReadKind.Count, PersonnelScope));

        var list = Encode(alternate);
        Assert.Equal("0001000002000701", Convert.ToHexString(list));
        Assert.Equal(alternate with { DistinctField = InventoryDistinctField.AssetDisplayName }, Decode(list));
        Assert.Throws<FormatException>(() => Decode(Convert.FromHexString("0001000002000704")));
        Assert.Throws<FormatException>(() => InventoryProofPayloadCodec.Decode(list, Current, InventoryReadKind.Count, PersonnelScope));
    }

    [Theory]
    [InlineData("0002000003006401")]
    [InlineData("0001008003006401")]
    [InlineData("0001004003006401")]
    [InlineData("0001000005006401")]
    [InlineData("0001000003000001")]
    [InlineData("0001000003006501")]
    [InlineData("0001000003006400")]
    [InlineData("00010000030064")]
    [InlineData("000100000300640100")]
    [InlineData("0001000100112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF03006401")]
    public void BadV1PayloadsAreRejected(string hex) =>
        Assert.Throws<FormatException>(() => Decode(Convert.FromHexString(hex)));

    [Fact]
    public void PayloadBoundsTimestampOverflowAndWrongEndianTerminalFailClosed()
    {
        Assert.Throws<FormatException>(() => Decode(new byte[2049]));
        var hugeTimestamp = Convert.FromHexString("000100207FFFFFFFFFFFFFFF03006401");
        Assert.Throws<FormatException>(() => Decode(hugeTimestamp, Historical));
        var mixedEndian = Convert.FromHexString("0001000267452301AB8967CD0123456789ABCDEF03006401");
        Assert.Throws<FormatException>(() => Decode(mixedEndian));
        Assert.Throws<FormatException>(() => Encode(new(new(), PageSize: int.MaxValue)));
        Assert.Throws<FormatException>(() => Encode(new(new(), Sort: (InventorySort)256)));
        Assert.Throws<FormatException>(() => Encode(new(new(), DistinctField: (InventoryDistinctField)0)));
        Assert.Throws<FormatException>(() => Encode(new(new(), Cursor: new(Guid.NewGuid(), Guid.NewGuid(), default, "",
            null, InventorySort.AssetIdAscending, 1, "", Asset))));
    }

    private static byte[] Encode(InventoryProofRequest request, InventoryProofOperation? operation = null,
        InventoryReadKind kind = InventoryReadKind.List, InventoryProofScope? scope = null) =>
        InventoryProofPayloadCodec.Encode(request, operation ?? Current, kind, scope ?? PersonnelScope);

    private static InventoryProofRequest Decode(byte[] bytes, InventoryProofOperation? operation = null) =>
        InventoryProofPayloadCodec.Decode(bytes, operation ?? Current, InventoryReadKind.List, PersonnelScope);

    private static void AssertGolden(InventoryProofRequest request, InventoryProofOperation operation, InventoryReadKind kind,
        string hex, string digestHex)
    {
        var encoded = Encode(request, operation, kind);
        Assert.Equal(hex, Convert.ToHexString(encoded));
        Assert.Equal(digestHex, Convert.ToHexString(SHA256.HashData(encoded)));
        var decoded = InventoryProofPayloadCodec.Decode(Convert.FromHexString(hex), operation, kind, PersonnelScope);
        Assert.Equal(request, decoded);
        Assert.Equal(encoded, Encode(decoded, operation, kind));
    }
}
