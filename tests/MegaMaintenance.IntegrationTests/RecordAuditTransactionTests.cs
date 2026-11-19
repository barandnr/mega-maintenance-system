using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RecordAuditTransactionTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("23514")]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task FailedMutationRollsBackWithoutHiddenRetryAndSameScopeCanRunACompleteNewTransaction(string state)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var unit = new RecordAuditTransaction(context, new RecordAuditTestStore.ServerActor(store.Session));
        var before = (await store.AuditsAsync()).Length;
        var id = Guid.NewGuid();
        var executions = 0;
        var error = await Assert.ThrowsAsync<PostgresException>(() => unit.ExecuteAsync(async token =>
        {
            executions++;
            context.Terminals.Add(Terminal.Create(id, "Synthetic rolled-back unit", TimeProvider.System));
            await context.SaveChangesAsync(token);
            await context.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION pg_temp.b27_failure(p_code text) RETURNS void LANGUAGE plpgsql AS $fault$
                BEGIN RAISE EXCEPTION 'Synthetic rollback' USING ERRCODE=p_code; END; $fault$;
                """, token);
            await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_temp.b27_failure({state})", token);
        }));
        Assert.Equal(state, error.SqlState);
        Assert.Equal(1, executions);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.False(await store.TerminalExistsAsync(id));
        Assert.Equal(before, (await store.AuditsAsync()).Length);
        await unit.ExecuteAsync(_ =>
        {
            context.Terminals.Add(Terminal.Create(id, "Synthetic complete retry", TimeProvider.System));
            return Task.CompletedTask;
        });
        Assert.True(await store.TerminalExistsAsync(id));
        Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id);
        Assert.Equal(before + 3, (await store.AuditsAsync()).Length);
    }

    [Fact]
    public async Task DeferredCommitFailurePreservesOriginalDatabaseErrorAndRollsBackUnit()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var unit = new RecordAuditTransaction(context, new RecordAuditTestStore.ServerActor(store.Session));
        var before = (await store.AuditsAsync()).Length;
        var id = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<PostgresException>(() => unit.ExecuteAsync(async token =>
        {
            await context.Database.ExecuteSqlRawAsync("""
                CREATE FUNCTION pg_temp.skip_responsibility() RETURNS trigger LANGUAGE plpgsql AS $fault$
                BEGIN RETURN NULL; END; $fault$;
                CREATE TRIGGER zz_b27_skip BEFORE INSERT ON maintenance."RecordResponsibilities"
                    FOR EACH ROW EXECUTE FUNCTION pg_temp.skip_responsibility();
                """, token);
            context.Terminals.Add(Terminal.Create(id, "Synthetic missing responsibility", TimeProvider.System));
        }));
        Assert.True(error.SqlState is "23503" or "23514");
        Assert.False(await store.TerminalExistsAsync(id));
        Assert.Equal(before, (await store.AuditsAsync()).Length);
    }

    [Fact]
    public async Task SessionExpiryDuringUnitPreventsNewMutationAndRollsBackActorContext()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE public.\"UserSessions\" SET \"IdleExpiresAtUtc\"=clock_timestamp()+interval '3 seconds' WHERE \"Id\"={store.Session.SessionId}");
        var unit = new RecordAuditTransaction(context, new RecordAuditTestStore.ServerActor(store.Session));
        var id = Guid.NewGuid();
        var before = (await store.AuditsAsync()).Length;
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => unit.ExecuteAsync(async token =>
        {
            await context.Database.ExecuteSqlRawAsync("SELECT pg_sleep(3.2)", token);
            context.Terminals.Add(Terminal.Create(id, "Synthetic expired mutation", TimeProvider.System));
        }));
        Assert.Equal("28000", Assert.IsType<PostgresException>(error.InnerException).SqlState);
        Assert.False(await store.TerminalExistsAsync(id));
        Assert.Equal(before, (await store.AuditsAsync()).Length);
    }
}
