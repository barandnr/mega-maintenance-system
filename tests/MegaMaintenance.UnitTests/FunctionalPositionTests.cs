using MegaMaintenance.Domain.Positions;

namespace MegaMaintenance.UnitTests;

public sealed class FunctionalPositionTests
{
    public static IEnumerable<object?[]> InvalidText()
    {
        yield return [false, null];
        foreach (var tag in new[] { false, true })
        {
            yield return [tag, ""];
            foreach (var c in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
                yield return [tag, new string(c, 3)];
        }
    }

    [Theory]
    [MemberData(nameof(InvalidText))]
    public void BothInitialAndNextRevisionRejectInvalidText(bool tag, string? value)
    {
        var id = Guid.NewGuid();
        var terminal = Guid.NewGuid();
        Assert.ThrowsAny<ArgumentException>(() => FunctionalPosition.Create(id, terminal, tag ? "Synthetic" : value!, tag ? value : null, TimeProvider.System));
        Assert.ThrowsAny<ArgumentException>(() => FunctionalPositionRevision.Next(terminal, id, 1, tag ? "Synthetic" : value!, tag ? value : null));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" fT-101 İıŞş 日本語 🔧 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public void CreationIncludesInitialRevisionAndPreservesOptionalNonuniqueTag(string? tag)
    {
        var id = Guid.NewGuid();
        var terminal = Guid.NewGuid();
        const string name = " Sentetik İıŞş 日本語 🔧 ";
        var position = FunctionalPosition.Create(id, terminal, name, tag, new FixedClock());
        var initial = Assert.Single(position.Revisions);
        var other = FunctionalPosition.Create(Guid.NewGuid(), terminal, name, tag, TimeProvider.System);
        Assert.NotEqual(position.Id, other.Id);
        Assert.Equal(id, position.Id);
        Assert.Equal(terminal, position.TerminalId);
        Assert.Equal(id, initial.PositionId);
        Assert.Equal(terminal, initial.TerminalId);
        Assert.Equal(1, initial.RevisionNumber);
        Assert.Null(initial.PreviousRevisionNumber);
        Assert.Equal(name, initial.DisplayName);
        Assert.Equal(tag, initial.TagNumber);
        Assert.Equal(tag, Assert.Single(other.Revisions).TagNumber);
        Assert.Equal(new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450), position.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, position.CreatedAtUtc.Kind);
        Assert.Throws<NotSupportedException>(() => ((ICollection<FunctionalPositionRevision>)position.Revisions).Clear());
        var next = FunctionalPositionRevision.Next(terminal, id, 1, name, tag);
        Assert.Equal(2, next.RevisionNumber);
        Assert.Equal(1, next.PreviousRevisionNumber);
        Assert.Equal(id, next.PositionId);
        Assert.Equal(terminal, next.TerminalId);
        Assert.Equal(name, next.DisplayName);
        Assert.Equal(tag, next.TagNumber);
        Assert.Single(position.Revisions);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("terminal")]
    public void EmptyIdentitiesAreRejectedForCreationAndRevision(string invalid)
    {
        var id = invalid == "id" ? Guid.Empty : Guid.NewGuid();
        var terminal = invalid == "terminal" ? Guid.Empty : Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => FunctionalPosition.Create(id, terminal, "Synthetic", null, TimeProvider.System));
        Assert.Throws<ArgumentException>(() => FunctionalPositionRevision.Next(terminal, id, 1, "Synthetic", null));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public void InvalidOrExhaustedPredecessorIsRejected(long previous) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FunctionalPositionRevision.Next(Guid.NewGuid(), Guid.NewGuid(), previous, "Synthetic", null));

    [Fact]
    public void ClockIsRequired() => Assert.Throws<ArgumentNullException>(() =>
        FunctionalPosition.Create(Guid.NewGuid(), Guid.NewGuid(), "Synthetic", null, null!));

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 11, 17, 12, 0, 0, TimeSpan.FromHours(3)).AddTicks(123457);
    }
}
