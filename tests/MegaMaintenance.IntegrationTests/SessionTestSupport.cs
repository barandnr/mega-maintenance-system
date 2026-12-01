using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class SessionTestClock : TimeProvider
{
    private long _ticks = DateTime.UtcNow.Ticks / 10 * 10;
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);
    public void Advance(TimeSpan amount) => Interlocked.Add(ref _ticks, amount.Ticks);
}

internal sealed class AuthApiFactory(string connectionString, TimeProvider? time = null, string environment = "Testing", bool bootstrap = false) : WebApplicationFactory<Program>
{
    // Bootstrap factories are used only for DDL/fixture inspection, never HTTP clients.
    internal string ApiConnectionString => !bootstrap && !string.IsNullOrEmpty(connectionString)
        && new NpgsqlConnectionStringBuilder(connectionString).Username == "mega_tests"
        ? HistoryTestEnvironment.ApiRuntimeConnection(connectionString) : connectionString;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ConnectionStrings:PostgreSql"] = ApiConnectionString }));
        if (time is not null)
            builder.ConfigureServices(services => services.Replace(ServiceDescriptor.Singleton(time)));
    }
}

internal static class SessionTestAccounts
{
    internal const string Password = "Synthetic-session-only!49x";
    internal static async Task<SessionUser> CreateAsync(IServiceProvider services, bool active = true, bool mfa = false,
        AccountKind kind = AccountKind.Customer)
    {
        await using var scope = services.CreateAsyncScope();
        var account = (await scope.ServiceProvider.GetRequiredService<IAccountStorage>().CreateAsync(
            "synthetic-a2-" + Guid.NewGuid().ToString("N"), Password, kind)).Account!;
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        // Synthetic fixture setup only; the application exposes no activation or MFA management use case.
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"AspNetUsers\" SET \"IsActive\" = {active}, \"TwoFactorEnabled\" = {mfa}, \"LockoutEnabled\" = FALSE WHERE \"Id\" = {account.Id}");
        return new SessionUser(account.Id, account.UserName);
    }

    internal static async Task<T> InScope<T>(IServiceProvider services, Func<IServiceProvider, Task<T>> action)
    {
        await using var scope = services.CreateAsyncScope();
        return await action(scope.ServiceProvider);
    }
}
