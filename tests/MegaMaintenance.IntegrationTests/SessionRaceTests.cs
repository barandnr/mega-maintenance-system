using System.Data.Common;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class SessionRaceTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LoginAndDeactivationSerializeInBothCommitOrders(bool loginFirst)
    {
        var barrier = new AccountLockBarrier();
        await using var provider = database.BuildProvider(barrier);
        var user = await SessionTestAccounts.CreateAsync(provider);
        barrier.Arm();
        var first = loginFirst ? Login(provider, user.UserName) : DeactivateAsGrant(provider, user.Id);
        await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = loginFirst ? DeactivateAsGrant(provider, user.Id) : Login(provider, user.UserName);
        await barrier.Contender.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(second.IsCompleted);
        barrier.Release.SetResult();
        var grants = await Task.WhenAll(first, second);
        if (loginFirst)
        {
            var grant = Assert.IsType<SessionGrant>(grants[0]);
            Assert.Null(await Validate(provider, grant, false));
        }
        else Assert.Null(grants[1]);
        Assert.Null(await Login(provider, user.UserName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LogoutAllAndLoginUseAccountLockCommitBoundary(bool loginFirst)
    {
        var barrier = new AccountLockBarrier();
        await using var provider = database.BuildProvider(barrier);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var old = (await Login(provider, user.UserName))!;
        barrier.Arm();
        var first = loginFirst ? Login(provider, user.UserName) : RevokeAsGrant(provider, old, true);
        await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = loginFirst ? RevokeAsGrant(provider, old, true) : Login(provider, user.UserName);
        await barrier.Contender.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(second.IsCompleted);
        barrier.Release.SetResult();
        var grants = await Task.WhenAll(first, second);
        var created = Assert.IsType<SessionGrant>(grants[loginFirst ? 0 : 1]);
        Assert.Null(await Validate(provider, old, false));
        Assert.Equal(!loginFirst, await Validate(provider, created, false) is not null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LogoutAndActivityCannotResurrectRevokedSession(bool refreshFirst)
    {
        var barrier = new AccountLockBarrier();
        await using var provider = database.BuildProvider(barrier);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        barrier.Arm();
        var first = refreshFirst ? Validate(provider, grant, true) : RevokeAsUser(provider, grant);
        await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var second = refreshFirst ? RevokeAsUser(provider, grant) : Validate(provider, grant, true);
        await barrier.Contender.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(second.IsCompleted);
        barrier.Release.SetResult();
        var results = await Task.WhenAll(first, second);
        Assert.Equal(refreshFirst, results[refreshFirst ? 0 : 1] is not null);
        Assert.Null(await Validate(provider, grant, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CommittedStampOrMfaChangeIsObservedByWaitingValidator(bool enableMfa)
    {
        var barrier = new AccountLockBarrier();
        await using var provider = database.BuildProvider(barrier);
        var user = await SessionTestAccounts.CreateAsync(provider);
        var grant = (await Login(provider, user.UserName))!;
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var stored = await context.Users.SingleAsync(x => x.Id == user.Id);
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<StoredUser>>();
        Assert.True((enableMfa ? await manager.SetTwoFactorEnabledAsync(stored, true)
            : await manager.UpdateSecurityStampAsync(stored)).Succeeded);
        barrier.ObserveOnly = true;
        barrier.Arm();
        var validation = Validate(provider, grant, false);
        await barrier.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(validation.IsCompleted);
        await transaction.CommitAsync();
        Assert.Null(await validation);
    }

    private static Task<SessionGrant?> Login(IServiceProvider provider, string name) => SessionTestAccounts.InScope(provider,
        s => s.GetRequiredService<IAuthenticationSessions>().LoginAsync(name, SessionTestAccounts.Password));
    private static Task<SessionUser?> Validate(IServiceProvider provider, SessionGrant grant, bool activity) => SessionTestAccounts.InScope(provider,
        s => s.GetRequiredService<IAuthenticationSessions>().ValidateAsync(grant.User.Id, grant.SessionId, activity));
    private static async Task<SessionGrant?> DeactivateAsGrant(IServiceProvider provider, Guid id)
    {
        Assert.Equal(AccountStorageError.None, await SessionTestAccounts.InScope(provider,
            s => s.GetRequiredService<IAccountStorage>().DeactivateAsync(id)));
        return null;
    }
    private static async Task<SessionGrant?> RevokeAsGrant(IServiceProvider provider, SessionGrant grant, bool all)
    {
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>().RevokeAsync(grant.User.Id, grant.SessionId, all);
        return null;
    }
    private static async Task<SessionUser?> RevokeAsUser(IServiceProvider provider, SessionGrant grant)
    {
        await RevokeAsGrant(provider, grant, false);
        return null;
    }

    private sealed class AccountLockBarrier : DbCommandInterceptor
    {
        private bool _armed;
        private int _started;
        private int _held;
        internal bool ObserveOnly { get; set; }
        internal TaskCompletionSource Held { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Contender { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal void Arm() => _armed = true;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_armed && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal))
            {
                Started.TrySetResult();
                if (Interlocked.Increment(ref _started) == 2) Contender.TrySetResult();
            }
            return ValueTask.FromResult(result);
        }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (_armed && !ObserveOnly && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)
                && Interlocked.Increment(ref _held) == 1)
            {
                Held.SetResult();
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
