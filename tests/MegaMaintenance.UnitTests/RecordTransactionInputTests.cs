using System.Data;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;

namespace MegaMaintenance.UnitTests;

public sealed class RecordTransactionInputTests
{
    [Theory]
    [InlineData("none")]
    [InlineData("empty-account")]
    [InlineData("empty-session")]
    public async Task MissingServerActorCannotStartUnitOrCallMutation(string missing)
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var session = missing == "none" ? null : new RecordActorSession(missing == "empty-account" ? Guid.Empty : Guid.NewGuid(),
            missing == "empty-session" ? Guid.Empty : Guid.NewGuid());
        var unit = new RecordAuditTransaction(context, new ActorContext(session));
        var called = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => unit.ExecuteAsync(_ => { called = true; return Task.CompletedTask; }));
        Assert.False(called);
    }

    [Fact]
    public async Task UnsupportedIsolationCannotStartUnitOrCallMutation()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var unit = new RecordAuditTransaction(context, new ActorContext(new(Guid.NewGuid(), Guid.NewGuid())));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => unit.ExecuteAsync(_ => Task.CompletedTask, IsolationLevel.ReadUncommitted));
        await Assert.ThrowsAsync<ArgumentNullException>(() => unit.ExecuteAsync(null!));
    }

    private sealed class ActorContext(RecordActorSession? session) : IRecordActorContext
    {
        public RecordActorSession? Current => session;
    }
}
