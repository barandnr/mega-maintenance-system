using MegaMaintenance.Domain.Assets;

namespace MegaMaintenance.UnitTests;

public sealed class PhysicalAssetTests
{
    public static IEnumerable<object?[]> InvalidText()
    {
        foreach (var field in new[] { "name", "manufacturer", "model", "serial" })
        {
            if (field is "name" or "serial") yield return [field, null];
            yield return [field, ""];
            foreach (var c in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
                yield return [field, new string(c, 3)];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidText))]
    public void InvalidTextIsRejectedWithoutNormalizingIt(string field, string? value) =>
        Assert.ThrowsAny<ArgumentException>(() => PhysicalAsset.Create(Guid.NewGuid(), field == "name" ? value! : "Synthetic",
            field == "manufacturer" ? value : null, field == "model" ? value : null,
            field == "serial" ? value : null, field == "serial" ? SerialNumberPresence.Provided : SerialNumberPresence.Unknown, TimeProvider.System));

    [Theory]
    [InlineData(SerialNumberPresence.Unknown, null)]
    [InlineData(SerialNumberPresence.Absent, null)]
    [InlineData(SerialNumberPresence.Provided, " ab-12 İıŞş 日本語 🔧 ")]
    public void IndependentIdentitiesPreserveNamesAndOptionalFacts(SerialNumberPresence presence, string? serial)
    {
        const string name = " Sentetik İıŞş e\u0301 日本語 🔧 ";
        var id = Guid.NewGuid();
        var first = PhysicalAsset.Create(id, name, null, null, serial, presence, TimeProvider.System);
        var second = PhysicalAsset.Create(Guid.NewGuid(), name, null, null, serial, presence, TimeProvider.System);
        Assert.Equal(id, first.Id);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(name, first.DisplayName);
        Assert.Equal(first.DisplayName, second.DisplayName);
        Assert.Null(first.Manufacturer);
        Assert.Null(first.Model);
        Assert.Equal(serial, first.SerialNumber);
        Assert.Equal(serial, second.SerialNumber);
        Assert.Equal(presence, first.SerialNumberPresence);
    }

    [Theory]
    [InlineData(SerialNumberPresence.Unknown, "")]
    [InlineData(SerialNumberPresence.Unknown, "Synthetic")]
    [InlineData(SerialNumberPresence.Absent, " ")]
    [InlineData(SerialNumberPresence.Absent, "Synthetic")]
    [InlineData((SerialNumberPresence)(-1), null)]
    [InlineData((SerialNumberPresence)3, null)]
    public void InconsistentOrUndefinedSerialPresenceIsRejected(SerialNumberPresence presence, string? serial) =>
        Assert.ThrowsAny<ArgumentException>(() => PhysicalAsset.Create(Guid.NewGuid(), "Synthetic", null, null, serial, presence, TimeProvider.System));

    [Fact]
    public void IdentityAndClockAreRequiredAndRegistrationUsesUtcMicroseconds()
    {
        Assert.Throws<ArgumentException>(() => PhysicalAsset.Create(Guid.Empty, "Synthetic", null, null, null, SerialNumberPresence.Unknown, TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => PhysicalAsset.Create(Guid.NewGuid(), "Synthetic", null, null, null, SerialNumberPresence.Unknown, null!));
        var id = Guid.NewGuid();
        var asset = PhysicalAsset.Create(id, "Synthetic", " Sentetik Üretici ", " model-a ", "s-12", SerialNumberPresence.Provided, new FixedClock());
        Assert.Equal(id, asset.Id);
        Assert.Equal(" Sentetik Üretici ", asset.Manufacturer);
        Assert.Equal(" model-a ", asset.Model);
        Assert.Equal(new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450), asset.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, asset.CreatedAtUtc.Kind);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.FromHours(3)).AddTicks(123457);
    }
}
