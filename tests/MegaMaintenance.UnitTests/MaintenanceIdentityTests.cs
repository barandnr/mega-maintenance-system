using MegaMaintenance.Domain.Organizations;
using MegaMaintenance.Domain.Terminals;

namespace MegaMaintenance.UnitTests;

public sealed class MaintenanceIdentityTests
{
    public static IEnumerable<object?[]> InvalidNames()
    {
        yield return [null];
        yield return [""];
        // Derive the independent oracle from .NET, not from the SQL constraint's character list.
        foreach (var character in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
            yield return [new string(character, 3)];
        yield return [" \t\r\n\u0085\u00A0\u1680\u2003\u2028\u202F\u205F\u3000"];
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void BothEntitiesRejectNullEmptyAndEveryUnicodeWhitespaceName(string? name)
    {
        Assert.ThrowsAny<ArgumentException>(() => Organization.Create(Guid.NewGuid(), name!, TimeProvider.System));
        Assert.ThrowsAny<ArgumentException>(() => Terminal.Create(Guid.NewGuid(), name!, TimeProvider.System));
    }

    [Theory]
    [InlineData("Sentetik Kuruluş İıŞşĞğ")]
    [InlineData(" \u00A0Örnek 日本語 🔧\u3000 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public void NamesArePreservedWithoutNormalizationOrImplicitUniqueness(string name)
    {
        var first = Organization.Create(Guid.NewGuid(), name, TimeProvider.System);
        var second = Organization.Create(Guid.NewGuid(), name, TimeProvider.System);
        var terminal = Terminal.Create(Guid.NewGuid(), name, TimeProvider.System);
        Assert.Equal(name, first.DisplayName);
        Assert.Equal(name, second.DisplayName);
        Assert.Equal(name, terminal.DisplayName);
        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.Id, terminal.Id);
    }

    [Fact]
    public void EmptyIdentitiesAndMissingServerClocksAreRejected()
    {
        Assert.Throws<ArgumentException>(() => Organization.Create(Guid.Empty, "Synthetic", TimeProvider.System));
        Assert.Throws<ArgumentException>(() => Terminal.Create(Guid.Empty, "Synthetic", TimeProvider.System));
        Assert.Throws<ArgumentNullException>(() => Organization.Create(Guid.NewGuid(), "Synthetic", null!));
        Assert.Throws<ArgumentNullException>(() => Terminal.Create(Guid.NewGuid(), "Synthetic", null!));
    }

    [Fact]
    public void SeparateIdentitySpacesPreserveTheAssignedIdsAndUseTheServerUtcClock()
    {
        var id = Guid.NewGuid();
        var time = new FixedClock();
        var organization = Organization.Create(id, "Synthetic", time);
        var terminal = Terminal.Create(id, "Synthetic", time);
        var expected = new DateTime(2026, 11, 16, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450);
        Assert.Equal(id, organization.Id);
        Assert.Equal(id, terminal.Id); // Independent types/tables, no inferred relationship.
        Assert.Equal(expected, organization.CreatedAtUtc);
        Assert.Equal(expected, terminal.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, organization.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, terminal.CreatedAtUtc.Kind);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.FromHours(3)).AddTicks(123457);
    }
}
