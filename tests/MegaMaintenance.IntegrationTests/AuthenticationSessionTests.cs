using System.Data.Common;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthenticationSessionTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task LoginNormalizesNamesIssuesIndependentSessionsAndResetsFailures()
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider);
        Assert.Null(await Login(provider, user.UserName, "wrong"));
        var first = Assert.IsType<SessionGrant>(await Login(provider, user.UserName.ToUpperInvariant()));
        var second = Assert.IsType<SessionGrant>(await Login(provider, user.UserName));
        Assert.NotEqual(first.SessionId, second.SessionId);
        Assert.Equal(user, first.User);
        Assert.Equal(user, await Validate(provider, first));
        await using var scope = provider.CreateAsyncScope();
        var stored = await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Users.SingleAsync(x => x.Id == user.Id);
        Assert.Equal(0, stored.AccessFailedCount);
        Assert.True(stored.LockoutEnabled);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task InactiveAndMfaAccountsCannotCreateSessions(bool active, bool mfa)
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider, active, mfa);
        Assert.Null(await Login(provider, user.UserName));
        Assert.Null(await Login(provider, "unknown-" + Guid.NewGuid()));
        await using var scope = provider.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().UserSessions.AnyAsync(x => x.UserId == user.Id));
    }

    [Fact]
    public async Task ConcurrentWrongPasswordsLockLegacyAccountForFifteenMinutesWithoutLostCounts()
    {
        var clock = new SessionTestClock();
        await using var provider = database.BuildProvider(time: clock);
        var user = await SessionTestAccounts.CreateAsync(provider);
        Assert.All(await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Login(provider, user.UserName, "wrong"))), Assert.Null);
        Assert.Null(await Login(provider, user.UserName));
        await using (var scope = provider.CreateAsyncScope())
        {
            var stored = await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Users.SingleAsync(x => x.Id == user.Id);
            Assert.True(stored.LockoutEnabled);
            Assert.Equal(clock.GetUtcNow() + TimeSpan.FromMinutes(15), stored.LockoutEnd);
        }
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.NotNull(await Login(provider, user.UserName));
        // Repeat a full lockout using simulated time, beyond the real clock's first window.
        for (var i = 0; i < 5; i++) Assert.Null(await Login(provider, user.UserName, "wrong"));
        Assert.Null(await Login(provider, user.UserName));
        clock.Advance(TimeSpan.FromMinutes(15));
        Assert.NotNull(await Login(provider, user.UserName));
    }

    [Theory]
    [InlineData("stamp")]
    [InlineData("inactive")]
    [InlineData("mfa")]
    [InlineData("missing")]
    [InlineData("mismatch")]
    public async Task EveryValidationChecksCurrentDatabaseState(string mutation)
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var stored = await context.Users.SingleAsync(x => x.Id == user.Id);
        switch (mutation)
        {
            case "stamp":
                Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<StoredUser>>().UpdateSecurityStampAsync(stored)).Succeeded);
                break;
            case "inactive":
                await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AspNetUsers\" SET \"IsActive\" = FALSE WHERE \"Id\" = {user.Id}");
                break;
            case "mfa":
                Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<StoredUser>>().SetTwoFactorEnabledAsync(stored, true)).Succeeded);
                break;
            case "missing": grant = grant with { SessionId = Guid.NewGuid() }; break;
            case "mismatch":
                var other = await SessionTestAccounts.CreateAsync(provider);
                grant = grant with { User = other };
                break;
        }
        Assert.Null(await Validate(provider, grant));
        Assert.Null(await Validate(provider, grant with { User = new SessionUser(Guid.NewGuid(), "synthetic") }));
    }

    [Fact]
    public async Task IdleExpiryIsExactAndPollingCannotExtendIt()
    {
        var clock = new SessionTestClock();
        await using var provider = database.BuildProvider(time: clock);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        clock.Advance(TimeSpan.FromMinutes(29));
        Assert.NotNull(await Validate(provider, grant));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(await Validate(provider, grant, true));
    }

    [Fact]
    public async Task ForegroundActivityRenewsIdleButNeverBeyondEightHours()
    {
        var clock = new SessionTestClock();
        await using var provider = database.BuildProvider(time: clock);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        for (var i = 0; i < 23; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(20));
            Assert.NotNull(await Validate(provider, grant, true));
        }
        await using var scope = provider.CreateAsyncScope();
        var row = await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().UserSessions.SingleAsync(x => x.Id == grant.SessionId);
        Assert.Equal(grant.AbsoluteExpiresAtUtc, row.IdleExpiresAtUtc);
        clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Null(await Validate(provider, grant, true));
    }

    [Fact]
    public async Task LogoutAndLogoutAllRevokeWithoutResurrectionAndFutureLoginsRemainPossible()
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider);
        var first = (await Login(provider, user.UserName))!;
        var second = (await Login(provider, user.UserName))!;
        await Revoke(provider, first, false);
        await Revoke(provider, first, false);
        Assert.Null(await Validate(provider, first, true));
        Assert.NotNull(await Validate(provider, second));
        await Revoke(provider, second, true);
        Assert.Null(await Validate(provider, second));
        var third = (await Login(provider, user.UserName))!;
        Assert.NotNull(await Validate(provider, third));
        await Revoke(provider, third with { User = new SessionUser(Guid.NewGuid(), "missing") }, true);
    }

    [Fact]
    public async Task DeactivationAtomicallyRotatesStampAndOldSessionsStayInvalidAfterSyntheticReactivation()
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        await using var scope = provider.CreateAsyncScope();
        Assert.Equal(AccountStorageError.None, await scope.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(user.Id));
        Assert.Null(await Login(provider, user.UserName));
        Assert.Null(await Validate(provider, grant));
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var row = await context.UserSessions.SingleAsync(x => x.Id == grant.SessionId);
        var stored = await context.Users.AsNoTracking().SingleAsync(x => x.Id == user.Id);
        Assert.NotEqual(row.SecurityStampAtIssue, stored.SecurityStamp);
        Assert.Equal("Deactivated", row.RevocationReason);
        await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AspNetUsers\" SET \"IsActive\" = TRUE WHERE \"Id\" = {user.Id}");
        Assert.Null(await Validate(provider, grant));
        Assert.NotNull(await Login(provider, user.UserName));
    }

    [Fact]
    public async Task FailureDuringRevocationRollsBackDeactivationAndStampChange()
    {
        var failure = new RevokeFailure();
        await using var provider = database.BuildProvider(failure);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        failure.Enabled = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => SessionTestAccounts.InScope(provider,
            s => s.GetRequiredService<IAccountStorage>().DeactivateAsync(user.Id)));
        failure.Enabled = false;
        Assert.NotNull(await Validate(provider, grant));
    }

    [Fact]
    public async Task DatabaseRejectsInvalidSessionTimesAndRevocationPairs()
    {
        await using var provider = database.BuildProvider();
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"UserSessions\" SET \"IdleExpiresAtUtc\" = \"CreatedAtUtc\" WHERE \"Id\" = {grant.SessionId}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"UserSessions\" SET \"RevokedAtUtc\" = now() WHERE \"Id\" = {grant.SessionId}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"UserSessions\" SET \"RevocationReason\" = 'Logout' WHERE \"Id\" = {grant.SessionId}"));
    }

    private static Task<SessionGrant?> Login(IServiceProvider services, string name, string password = SessionTestAccounts.Password) =>
        SessionTestAccounts.InScope(services, s => s.GetRequiredService<IAuthenticationSessions>().LoginAsync(name, password));
    private static Task<SessionUser?> Validate(IServiceProvider services, SessionGrant grant, bool activity = false) =>
        SessionTestAccounts.InScope(services, s => s.GetRequiredService<IAuthenticationSessions>().ValidateAsync(grant.User.Id, grant.SessionId, activity));
    private static async Task Revoke(IServiceProvider services, SessionGrant grant, bool all)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>().RevokeAsync(grant.User.Id, grant.SessionId, all);
    }

    private sealed class RevokeFailure : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Enabled && command.CommandText.StartsWith("UPDATE \"UserSessions\"", StringComparison.Ordinal))
                throw new InvalidOperationException("Synthetic revocation failure.");
            return ValueTask.FromResult(result);
        }
    }
}
