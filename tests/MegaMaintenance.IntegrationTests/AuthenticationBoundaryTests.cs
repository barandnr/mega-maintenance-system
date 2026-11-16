using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthenticationBoundaryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task HealthAndSessionPollingDoNotExtendIdleAndExpiredCookieCannotBeReplayed()
    {
        var clock = new SessionTestClock();
        await using var factory = new AuthApiFactory(database.ConnectionString, clock);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        using var login = await browser.Login(user.UserName);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(29));
        using var health = await browser.Send(HttpMethod.Get, "/api/health");
        using var poll = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.OK, poll.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(1));
        using var expired = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        clock.Advance(TimeSpan.FromHours(8));
        using var absolute = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.Unauthorized, absolute.StatusCode);
    }

    [Fact]
    public async Task ChunkedBodiesCannotBypassTheSizeLimit()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        using var browser = new ApiBrowser(factory);
        using var content = new StreamContent(new UnseekableBody(new byte[4097]));
        content.Headers.ContentType = new("application/json");
        Assert.Null(content.Headers.ContentLength);
        using var response = await browser.Send(HttpMethod.Post, "/api/auth/login", await browser.Token(), content);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task ExpensiveLoginConcurrencyIsBoundedAtFourWithoutQueueing()
    {
        var blocked = new BlockedSessions();
        await using var factory = new AuthApiFactory(database.ConnectionString).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.Replace(ServiceDescriptor.Scoped<IAuthenticationSessions>(_ => blocked))));
        using var browser = new ApiBrowser(factory);
        var token = await browser.Token();
        var requests = Enumerable.Range(0, 4).Select(_ => browser.Send(HttpMethod.Post, "/api/auth/login", token,
            JsonContent.Create(new { userName = "synthetic", password = "synthetic" }))).ToArray();
        await blocked.AllEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try
        {
            using var rejected = await browser.Send(HttpMethod.Post, "/API/AUTH/LOGIN/", token,
                JsonContent.Create(new { userName = "synthetic", password = "synthetic" }));
            Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        }
        finally { blocked.Release.SetResult(); }
        foreach (var response in await Task.WhenAll(requests))
        {
            using (response) Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task ResponsesAndLogsExcludeCredentialsStampsSessionsAndDatabaseErrors()
    {
        var logs = new CapturedLogs();
        await using var factory = new AuthApiFactory(database.ConnectionString).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(logs))));
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var browser = new ApiBrowser(factory);
        using var login = await browser.Login(user.UserName);
        using var wrong = await browser.Login(user.UserName, "synthetic-wrong-password");
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var row = await context.UserSessions.AsNoTracking().SingleAsync(x => x.UserId == user.Id);
        var responseText = await login.Content.ReadAsStringAsync() + await wrong.Content.ReadAsStringAsync();
        var logged = string.Join('\n', logs.Messages);
        foreach (var secret in new[] { SessionTestAccounts.Password, "synthetic-wrong-password", row.SecurityStampAtIssue, row.Id.ToString() })
        {
            Assert.DoesNotContain(secret, responseText, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, logged, StringComparison.Ordinal);
        }
        Assert.DoesNotContain(user.UserName, logged, StringComparison.Ordinal);
        var errors = new CapturedLogs();
        await using var broken = new AuthApiFactory("Host=127.0.0.1;Port=1;Database=synthetic_db_detail_tests;Username=synthetic;Pooling=false;Timeout=1")
            .WithWebHostBuilder(builder => builder.ConfigureServices(services => services.AddLogging(logging => logging.AddProvider(errors))));
        using var failing = new ApiBrowser(broken);
        using var failure = await failing.Login("synthetic-private-name");
        Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
        var output = await failure.Content.ReadAsStringAsync() + string.Join('\n', errors.Messages);
        foreach (var secret in new[] { "Npgsql", "synthetic_db_detail_tests", "synthetic-private-name", SessionTestAccounts.Password })
            Assert.DoesNotContain(secret, output, StringComparison.Ordinal);
    }

    private sealed class UnseekableBody(byte[] content) : MemoryStream(content)
    {
        public override bool CanSeek => false;
    }

    private sealed class BlockedSessions : IAuthenticationSessions
    {
        private int _entered;
        internal TaskCompletionSource AllEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SessionGrant?> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _entered) == 4) AllEntered.SetResult();
            await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            return null;
        }
        public Task<SessionUser?> ValidateAsync(Guid userId, Guid sessionId, bool userActivity, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task RevokeAsync(Guid userId, Guid sessionId, bool allSessions, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class CapturedLogs : ILoggerProvider
    {
        internal ConcurrentQueue<string> Messages { get; } = new();
        public ILogger CreateLogger(string categoryName) => new CapturedLogger(Messages);
        public void Dispose() { }
    }
    private sealed class CapturedLogger(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            messages.Enqueue(formatter(state, exception) + exception?.ToString());
    }
}
