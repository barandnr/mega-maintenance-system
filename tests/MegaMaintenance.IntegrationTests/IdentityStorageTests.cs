using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

public sealed class IdentityDatabaseFixture : IAsyncLifetime
{
    private static readonly string[] LocalHosts = ["localhost", "127.0.0.1", "::1"];
    public string ConnectionString { get; private set; } = "";

    public async Task InitializeAsync()
    {
        ConnectionString = Environment.GetEnvironmentVariable("MEGA_TEST_POSTGRES_CONNECTION")
            ?? throw new InvalidOperationException("An explicit PostgreSQL 18 test connection is required.");
        var settings = new NpgsqlConnectionStringBuilder(ConnectionString);
        Assert.True(settings.Database?.EndsWith("_tests", StringComparison.Ordinal) == true);
        Assert.Contains(settings.Host, LocalHosts);
        Assert.NotEqual(Environment.GetEnvironmentVariable("ConnectionStrings__PostgreSql"), ConnectionString);
        await HistoryTestEnvironment.PrepareAsync(ConnectionString);
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        Assert.Equal(18, connection.PostgreSqlVersion.Major);
        await using var provider = BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IdentityStorageContext>().Database.MigrateAsync();
        await HistoryTestEnvironment.GrantApiIdentityAsync(ConnectionString);
    }

    internal ServiceProvider BuildProvider(IInterceptor? interceptor = null, TimeProvider? time = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (time is not null) services.AddSingleton(time);
        services.AddIdentityStorage(ConnectionString);
        if (interceptor is not null)
            services.AddDbContext<IdentityStorageContext>(options => options.AddInterceptors(interceptor));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public Task DisposeAsync() => Task.CompletedTask; // No destructive database cleanup.
}

[CollectionDefinition("Identity database")]
public sealed class IdentityDatabaseGroup : ICollectionFixture<IdentityDatabaseFixture>;

[Collection("Identity database")]
public sealed class IdentityStorageTests(IdentityDatabaseFixture database)
{
    private static readonly string[] ApprovedTables = ["AspNetRoleClaims", "AspNetRoles", "AspNetUserClaims", "AspNetUserLogins", "AspNetUserRoles", "AspNetUserTokens", "AspNetUsers", "UserSessions"];
    private const string SyntheticPassword = "Synthetic-only!49x";
    private static string NewName() => "synthetic-" + Guid.NewGuid().ToString("N");

    [Theory]
    [InlineData(AccountKind.MegaPersonnel)]
    [InlineData(AccountKind.Customer)]
    public async Task StoresSeparateAccountsWithSafeDefaultsAndIdentityHash(AccountKind kind)
    {
        await using var provider = database.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IAccountStorage>();
        var result = await storage.CreateAsync(NewName(), SyntheticPassword, kind);
        Assert.Equal(AccountStorageError.None, result.Error);
        var account = Assert.IsType<AccountSummary>(result.Account);
        Assert.NotEqual(Guid.Empty, account.Id);
        Assert.Equal(kind, account.AccountKind);
        Assert.False(account.IsActive);
        Assert.Null(account.DeactivatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, account.CreatedAtUtc.Kind);
        Assert.Equal(account, await storage.FindAsync(account.Id));
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var user = await context.Users.AsNoTracking().SingleAsync(x => x.Id == account.Id);
        Assert.NotNull(user.PasswordHash);
        Assert.NotEqual(SyntheticPassword, user.PasswordHash);
        Assert.Equal(user.UserName!.ToUpperInvariant(), user.NormalizedUserName);
        Assert.True(await storage.VerifyPasswordAsync(account.Id, SyntheticPassword));
        Assert.False(await storage.VerifyPasswordAsync(account.Id, "wrong"));
        Assert.False(await storage.VerifyPasswordAsync(Guid.NewGuid(), SyntheticPassword));
        Assert.Null(await storage.FindAsync(Guid.NewGuid()));
        Assert.False(await context.UserRoles.AnyAsync(x => x.UserId == account.Id));
        Assert.False(await context.UserClaims.AnyAsync(x => x.UserId == account.Id));
    }

    [Fact]
    public async Task NormalizedNamesAreUniqueAndErrorsDoNotExposeSecrets()
    {
        await using var provider = database.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IAccountStorage>();
        var name = NewName();
        Assert.NotNull((await storage.CreateAsync(name, SyntheticPassword, AccountKind.Customer)).Account);
        var duplicate = await storage.CreateAsync(name.ToUpperInvariant(), SyntheticPassword, AccountKind.MegaPersonnel);
        Assert.Equal(AccountStorageError.DuplicateUserName, duplicate.Error);
        Assert.Null(duplicate.Account);
        Assert.DoesNotContain(SyntheticPassword, duplicate.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "valid", 1, AccountStorageError.InvalidAccount)]
    [InlineData("   ", "valid", 1, AccountStorageError.InvalidAccount)]
    [InlineData("bad name", SyntheticPassword, 1, AccountStorageError.InvalidAccount)]
    [InlineData("valid", "", 1, AccountStorageError.InvalidPassword)]
    [InlineData("valid", "weak", 1, AccountStorageError.InvalidPassword)]
    [InlineData("valid", "valid", 0, AccountStorageError.InvalidAccount)]
    [InlineData("valid", "valid", 3, AccountStorageError.InvalidAccount)]
    public async Task RejectsInvalidInputsWithoutPersisting(string name, string password, int kind, AccountStorageError error)
    {
        await using var provider = database.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountStorage>()
            .CreateAsync(name, password, (AccountKind)kind);
        Assert.Equal(error, result.Error);
        Assert.Null(result.Account);
    }

    [Fact]
    public async Task DeactivationPersistsAndDoesNotChangeKindOrCreationTime()
    {
        await using var provider = database.BuildProvider();
        AccountSummary original;
        await using (var scope = provider.CreateAsyncScope())
        {
            var storage = scope.ServiceProvider.GetRequiredService<IAccountStorage>();
            original = (await storage.CreateAsync(NewName(), SyntheticPassword, AccountKind.Customer)).Account!;
            // Synthetic setup only: no activation use case is exposed by the application.
            var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
            await context.Database.ExecuteSqlInterpolatedAsync($"UPDATE \"AspNetUsers\" SET \"IsActive\" = TRUE WHERE \"Id\" = {original.Id}");
            context.ChangeTracker.Clear();
            Assert.Equal(AccountStorageError.None, await storage.DeactivateAsync(original.Id));
            Assert.Equal(AccountStorageError.None, await storage.DeactivateAsync(original.Id));
            Assert.Equal(AccountStorageError.NotFound, await storage.DeactivateAsync(Guid.NewGuid()));
        }
        await using var freshScope = provider.CreateAsyncScope();
        var account = await freshScope.ServiceProvider.GetRequiredService<IAccountStorage>().FindAsync(original.Id);
        Assert.NotNull(account);
        Assert.False(account.IsActive);
        Assert.NotNull(account.DeactivatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, account.DeactivatedAtUtc.Value.Kind);
        Assert.Equal(original.AccountKind, account.AccountKind);
        Assert.Equal(original.CreatedAtUtc, account.CreatedAtUtc);
    }

    [Fact]
    public async Task StaleDeactivationReturnsConflict()
    {
        await using var provider = database.BuildProvider();
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        var storage = first.ServiceProvider.GetRequiredService<IAccountStorage>();
        var account = (await storage.CreateAsync(NewName(), SyntheticPassword, AccountKind.MegaPersonnel)).Account!;
        await second.ServiceProvider.GetRequiredService<IdentityStorageContext>().Users.SingleAsync(x => x.Id == account.Id);
        Assert.Equal(AccountStorageError.None, await storage.DeactivateAsync(account.Id));
        Assert.Equal(AccountStorageError.Conflict,
            await second.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(account.Id));
    }

    [Fact]
    public async Task ConcurrentNameCollisionIsCaughtAtDatabaseAndScopeCanBeReused()
    {
        var barrier = new InsertBarrier();
        await using var provider = database.BuildProvider(barrier);
        await using var first = provider.CreateAsyncScope();
        await using var second = provider.CreateAsyncScope();
        var name = NewName();
        var results = await Task.WhenAll(
            first.ServiceProvider.GetRequiredService<IAccountStorage>().CreateAsync(name, SyntheticPassword, AccountKind.Customer),
            second.ServiceProvider.GetRequiredService<IAccountStorage>().CreateAsync(name.ToUpperInvariant(), SyntheticPassword, AccountKind.Customer));
        Assert.Single(results, x => x.Error == AccountStorageError.None);
        Assert.Single(results, x => x.Error == AccountStorageError.DuplicateUserName);
        barrier.Disabled = true;
        foreach (var scope in new[] { first, second })
        {
            Assert.NotNull((await scope.ServiceProvider.GetRequiredService<IAccountStorage>()
                .CreateAsync(NewName(), SyntheticPassword, AccountKind.Customer)).Account);
        }
    }

    [Fact]
    public async Task KindCannotChangeThroughTrackedProfileUpdatesAndAssignmentsAreClosed()
    {
        await using var provider = database.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var storage = scope.ServiceProvider.GetRequiredService<IAccountStorage>();
        var account = (await storage.CreateAsync(NewName(), SyntheticPassword, AccountKind.Customer)).Account!;
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var user = await context.Users.SingleAsync(x => x.Id == account.Id);
        context.Entry(user).Property(x => x.AccountKind).CurrentValue = AccountKind.MegaPersonnel;
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        context.ChangeTracker.Clear();
        Assert.Equal(AccountKind.Customer, (await storage.FindAsync(account.Id))!.AccountKind);
        user = await context.Users.SingleAsync(x => x.Id == account.Id);
        context.Entry(user).Property(x => x.AccountKind).CurrentValue = (AccountKind)99;
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        context.ChangeTracker.Clear();
        context.UserRoles.Add(new IdentityUserRole<Guid> { UserId = account.Id, RoleId = Guid.NewGuid() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => context.SaveChangesAsync());
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
    }

    [Fact]
    public async Task DatabaseConstraintsRejectBypassesAndMigrationHasOnlyApprovedTables()
    {
        await using var provider = database.BuildProvider();
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var account = (await scope.ServiceProvider.GetRequiredService<IAccountStorage>()
            .CreateAsync(NewName(), SyntheticPassword, AccountKind.Customer)).Account!;
        var error = await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AspNetUsers\" SET \"AccountKind\" = 99 WHERE \"Id\" = {account.Id}"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AspNetUsers\" SET \"UserName\" = ' ' WHERE \"Id\" = {account.Id}"));
        await Assert.ThrowsAsync<PostgresException>(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AspNetUsers\" SET \"NormalizedUserName\" = NULL WHERE \"Id\" = {account.Id}"));
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.Equal(ApprovedTables,
            context.Model.GetEntityTypes().Select(x => x.GetTableName()!).Order(StringComparer.Ordinal));
        var migrator = context.GetService<IMigrator>();
        Assert.Contains("DROP TABLE", migrator.GenerateScript(fromMigration: context.Database.GetMigrations().Last(), toMigration: "0"), StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE", migrator.GenerateScript(fromMigration: "0"), StringComparison.Ordinal);
        // Cover a successful synchronous save as well; no production data is touched.
        Assert.Equal(0, context.SaveChanges());
    }

    [Fact]
    public void DesignFactoryBuildsTheSameModelWithoutConnecting()
    {
        using var context = new IdentityStorageDesignFactory().CreateDbContext([]);
        Assert.Equal(8, context.Model.GetEntityTypes().Count());
    }

    private sealed class InsertBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;
        public bool Disabled { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!Disabled)
            {
                if (Interlocked.Increment(ref _arrived) == 2) _ready.SetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            }
            return result;
        }
    }
}
