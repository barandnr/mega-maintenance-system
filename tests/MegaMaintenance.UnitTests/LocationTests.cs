using MegaMaintenance.Domain.Locations;

namespace MegaMaintenance.UnitTests;

public sealed class LocationTests
{
    public static IEnumerable<object?[]> InvalidNames()
    {
        yield return [null];
        yield return [""];
        foreach (var character in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
            yield return [new string(character, 3)];
        yield return [" \t\r\n\u0085\u00A0\u1680\u2003\u2028\u202F\u205F\u3000"];
    }

    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void RejectsEveryDotNetWhitespaceName(string? name) =>
        Assert.ThrowsAny<ArgumentException>(() => Location.Create(Guid.NewGuid(), Guid.NewGuid(), null, name!, TimeProvider.System));

    [Theory]
    [InlineData("id")]
    [InlineData("terminal")]
    [InlineData("empty-parent")]
    [InlineData("self-parent")]
    public void RejectsInvalidIdentityOrParent(string condition)
    {
        var id = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => Location.Create(condition == "id" ? Guid.Empty : id,
            condition == "terminal" ? Guid.Empty : Guid.NewGuid(),
            condition == "empty-parent" ? Guid.Empty : condition == "self-parent" ? id : null, "Synthetic", TimeProvider.System));
    }

    [Theory]
    [InlineData("Sentetik İıŞşĞğ")]
    [InlineData(" \u00A0日本語 🔧\u3000 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public void NamesArePreservedAndDoNotIdentifyLocations(string name)
    {
        var terminal = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var first = Location.Create(Guid.NewGuid(), terminal, parent, name, TimeProvider.System);
        var second = Location.Create(Guid.NewGuid(), terminal, parent, name, TimeProvider.System);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(name, first.DisplayName);
        Assert.Equal(name, second.DisplayName);
        Assert.Equal(terminal, first.TerminalId);
        Assert.Equal(parent, first.ParentId);
    }

    [Fact]
    public void ServerClockIsRequiredAndCreationUsesUtcMicroseconds()
    {
        Assert.Throws<ArgumentNullException>(() => Location.Create(Guid.NewGuid(), Guid.NewGuid(), null, "Synthetic", null!));
        var id = Guid.NewGuid();
        var terminal = Guid.NewGuid();
        var location = Location.Create(id, terminal, null, "Synthetic", new FixedClock());
        Assert.Equal(id, location.Id);
        Assert.Equal(terminal, location.TerminalId);
        Assert.Null(location.ParentId);
        Assert.Equal(new DateTime(2026, 11, 16, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450), location.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, location.CreatedAtUtc.Kind);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() =>
            new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.FromHours(3)).AddTicks(123457);
    }
}
