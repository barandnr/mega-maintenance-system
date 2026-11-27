using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace PostgresNativeVerifier;

internal static class HttpsA2Cases
{
    private const string ProbePath = "/synthetic-c3a3b/verify-a2";

    internal static async Task<int> RunAsync(VerifierFixture fixture, string apiConnectionString, ScratchKey key)
    {
        await InstallAsync(fixture.Admin);
        var settings = new NpgsqlConnectionStringBuilder(apiConnectionString) { Options = "-c search_path=public,pg_catalog" };
        Checks.Require(settings.Username == VerifierFixture.General && settings.Host == "127.0.0.1"
            && settings.Port == fixture.Admin.Port && settings.Database == fixture.Admin.Database,
            "The isolated HTTPS host must use the attested restricted Identity login.");
        await using var executor = fixture.Pool();
        Func<CancellationToken, Task>? onBeforeVerify = null;
        var proof = new HttpsA2Proof(executor, key, token => Interlocked.Exchange(ref onBeforeVerify, null)?.Invoke(token)
            ?? Task.CompletedTask);
        await using var observer = fixture.Pool(VerifierFixture.Observer);
        var commitProbe = new HttpsCommitResponse(proof, observer);
        await using var factory = new HttpsFactory(settings.ConnectionString, proof, commitProbe);
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps()));
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
        var address = addresses?.Addresses.Single().Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        Checks.Require(address is not null && address.StartsWith("https://localhost:", StringComparison.Ordinal),
            "Expected OS-validated loopback HTTPS.");
        var configured = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("PostgreSql");
        Checks.Require(configured == settings.ConnectionString, "The HTTPS host did not use scratch Identity storage.");

        var cookies = new CookieContainer();
        using var browser = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = true,
            UseProxy = false,
            CookieContainer = cookies
        })
        {
            BaseAddress = new Uri(address!)
        };
        using var health = await browser.GetAsync("/api/health");
        Checks.Require(health.StatusCode == HttpStatusCode.OK, "Trusted HTTPS health request failed.");
        var beforeLogin = Nonce(fixture.Admin);
        var retainedChallenges = ChallengeCount(fixture.Admin);
        await ExpectProbeAsync(browser, HttpStatusCode.Unauthorized);
        Checks.Require(Nonce(fixture.Admin) == beforeLogin, "An anonymous request advanced the nonce.");

        var (account, password) = await CreateAccountAsync(fixture.Admin, factory.Services);
        using (var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login"))
        {
            login.Headers.Add("X-CSRF-TOKEN", await TokenAsync(browser));
            login.Content = JsonContent.Create(new { userName = account.UserName, password });
            using var response = await browser.SendAsync(login);
            Checks.Require(response.StatusCode == HttpStatusCode.OK, "Real A2 cookie login failed.");
        }
        var session = VerifierFixture.Scalar(fixture.Admin, """
            SELECT "Id" FROM public."UserSessions" WHERE "UserId" = $1 AND "RevokedAtUtc" IS NULL
            """, null, account.Id) is Guid id ? id : throw new TestFailure("Missing real A2 session after the HTTPS login.");
        Checks.Require(VerifierFixture.Execute(fixture.Admin, """
            UPDATE c3a2b_private.actor_sessions SET account_id = $1, session_id = $2 WHERE login_role = 'c3a2b_executor'
            """, null, account.Id, session) == 1, "Could not bind the test executor to the real synthetic session.");
        await ExpectProbeAsync(browser, HttpStatusCode.BadRequest);
        Checks.Require(Nonce(fixture.Admin) == beforeLogin, "A request without CSRF advanced the nonce.");

        var token = await TokenAsync(browser);
        var unrelatedId = Guid.NewGuid();
        await ExpectProbeAsync(browser, HttpStatusCode.NoContent, token, unrelatedId);
        var afterAccepted = VerifyRollback(fixture.Admin, beforeLogin + 2, retainedChallenges);

        Volatile.Write(ref onBeforeVerify, cancellation => Task.Delay(Timeout.InfiniteTimeSpan, cancellation));
        await ExpectProbeAsync(browser, HttpStatusCode.Forbidden, token);
        var afterTimeout = VerifyRollback(fixture.Admin, afterAccepted + 1, retainedChallenges);
        await ExpectProbeAsync(browser, HttpStatusCode.NoContent, token);
        var afterRecovery = VerifyRollback(fixture.Admin, afterTimeout + 2, retainedChallenges);

        var (commitCases, committedEvidence) = await HttpsCommitCases.RunAsync(browser, cookies, token, fixture.Admin, commitProbe);
        afterRecovery = Nonce(fixture.Admin);
        retainedChallenges = ChallengeCount(fixture.Admin);

        var idleExpiry = VerifierFixture.Scalar(fixture.Admin, """
            SELECT "IdleExpiresAtUtc" FROM public."UserSessions" WHERE "Id" = $1
            """, null, session) is DateTime expiry ? expiry : throw new TestFailure("Missing initial idle expiry.");
        Volatile.Write(ref onBeforeVerify, async cancellation =>
        {
            await using var authConnection = new NpgsqlConnection(settings.ConnectionString);
            await authConnection.OpenAsync(cancellation);
            await using var command = VerifierFixture.Command(authConnection, """
                UPDATE public."UserSessions" SET "IdleExpiresAtUtc" = pg_catalog.clock_timestamp() WHERE "Id" = $1
                """, null, session);
            Checks.Require(await command.ExecuteNonQueryAsync(cancellation) == 1, "Synthetic idle expiry could not be scheduled.");
        });
        await ExpectProbeAsync(browser, HttpStatusCode.Forbidden, token);
        var afterExpiry = VerifyRollback(fixture.Admin, afterRecovery + 2, retainedChallenges);
        Checks.Require(VerifierFixture.Execute(fixture.Admin, """
            UPDATE public."UserSessions" SET "IdleExpiresAtUtc" = $1 WHERE "Id" = $2
            """, null, idleExpiry, session) == 1, "The fixture could not restore its initial idle expiry for the revoke case.");

        var revokeCalls = 0;
        Volatile.Write(ref onBeforeVerify, async cancellation =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>()
                .RevokeAsync(account.Id, session, false, cancellation);
            Interlocked.Increment(ref revokeCalls);
        });
        await ExpectProbeAsync(browser, HttpStatusCode.Forbidden, token);
        Checks.Require(revokeCalls == 1, "Expected a real A2 revoke after challenge issuance.");
        var afterRevoked = VerifyRollback(fixture.Admin, afterExpiry + 2, retainedChallenges);
        await ExpectProbeAsync(browser, HttpStatusCode.Unauthorized, token);
        Checks.Require(Nonce(fixture.Admin) == afterRevoked, "A revoked cookie reached a new DB challenge.");
        VerifyPrivileges(fixture.Admin);
        await HttpsCommitCases.VerifyObserverFenceAsync(fixture, commitProbe, committedEvidence);
        Console.WriteLine($"PASS real HTTPS commit-gated response ({commitCases + 1} cases)");
        return 10;
    }

    private static async Task InstallAsync(NpgsqlConnection admin)
    {
        VerifierFixture.Execute(admin, "SET search_path TO public, pg_catalog");
        try
        {
            var services = new ServiceCollection().AddLogging().AddIdentityStorage(admin.ConnectionString);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
            context.Database.SetDbConnection(admin, contextOwnsConnection: false);
            await context.Database.MigrateAsync();
        }
        finally
        {
            VerifierFixture.Execute(admin, "SET search_path TO pg_catalog");
        }

        using var transaction = admin.BeginTransaction();
        VerifierFixture.Execute(admin, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "HttpsA2Verifier.sql")), transaction);
        VerifierFixture.Execute(admin, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "HttpsCommit.sql")), transaction);
        transaction.Commit();
    }

    private static async Task<(SessionUser Account, string Password)> CreateAccountAsync(NpgsqlConnection admin,
        IServiceProvider services)
    {
        var password = "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        await using var scope = services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IAccountStorage>()
            .CreateAsync("synthetic-c3a3b-" + Guid.NewGuid().ToString("N"), password, AccountKind.Customer);
        var account = result.Account ?? throw new TestFailure("Could not create the synthetic A2 account.");
        Checks.Require(VerifierFixture.Execute(admin, """
            UPDATE public."AspNetUsers" SET "IsActive" = true WHERE "Id" = $1
            """, null, account.Id) == 1, "Could not activate the synthetic test account.");
        return (new SessionUser(account.Id, account.UserName), password);
    }

    private static long Nonce(NpgsqlConnection admin) =>
        (long)(VerifierFixture.Scalar(admin, "SELECT last_value FROM c3a2b_private.challenge_nonce")
            ?? throw new TestFailure("The native nonce sequence did not return a value."));

    private static long ChallengeCount(NpgsqlConnection admin) =>
        (long)(VerifierFixture.Scalar(admin, "SELECT count(*) FROM c3a2b_private.challenges")
            ?? throw new TestFailure("The native challenge table did not return a count."));

    private static long VerifyRollback(NpgsqlConnection admin, long expectedNonce, long retainedChallenges)
    {
        var actualNonce = Nonce(admin);
        Checks.Require(actualNonce == expectedNonce, "Unexpected native issuance or consumption count.");
        Checks.Require(ChallengeCount(admin) == retainedChallenges, "The HTTPS proof transaction left a committed challenge.");
        return actualNonce;
    }

    private static async Task<string> TokenAsync(HttpClient browser)
    {
        using var response = await browser.GetAsync("/api/auth/antiforgery");
        Checks.Require(response.StatusCode == HttpStatusCode.OK, "Could not obtain a real A2 CSRF token.");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("requestToken").GetString()!;
    }

    private static async Task ExpectProbeAsync(HttpClient browser, HttpStatusCode expected, string? token = null,
        Guid? unrelatedId = null)
    {
        var path = unrelatedId is { } id ? $"{ProbePath}?accountId={id}&sessionId={id}" : ProbePath;
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null)
            request.Headers.Add("X-CSRF-TOKEN", token);
        if (unrelatedId is not null)
            request.Content = JsonContent.Create(new { accountId = unrelatedId, sessionId = unrelatedId });
        using var response = await browser.SendAsync(request);
        Checks.Require(response.StatusCode == expected && (await response.Content.ReadAsByteArrayAsync()).Length == 0,
            $"Expected a bodyless HTTP {(int)expected}, received {(int)response.StatusCode}.");
        if (expected is HttpStatusCode.NoContent or HttpStatusCode.Forbidden or HttpStatusCode.BadRequest)
            Checks.Require(response.Headers.CacheControl?.NoStore == true, "Test probe response missing no-store.");
    }

    private static void VerifyPrivileges(NpgsqlConnection admin) =>
        Checks.Require(Equals(true, VerifierFixture.Scalar(admin, """
            SELECT has_function_privilege('c3a2b_executor', 'c3a3b_api.verify_a2_and_consume(bytea,bytea)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_general', 'c3a3b_api.verify_a2_and_consume(bytea,bytea)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_history', 'c3a3b_api.verify_a2_and_consume(bytea,bytea)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_executor', 'c3a2b_api.verify_and_consume(bytea,bytea)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_history', 'c3a2b_api.verify_and_consume(bytea,bytea)', 'EXECUTE')
                AND NOT has_column_privilege('c3a2b_executor', 'c3a2b_private.keys', 'key_bytes', 'SELECT')
                AND NOT has_any_column_privilege('c3a2b_executor', 'public."UserSessions"', 'SELECT')
                AND NOT has_any_column_privilege('c3a2b_executor', 'public."AspNetUsers"', 'SELECT')
                AND NOT has_any_column_privilege('c3a2b_executor', 'public."UserSessions"', 'INSERT,UPDATE')
                AND NOT has_any_column_privilege('c3a2b_executor', 'public."AspNetUsers"', 'INSERT,UPDATE')
            """)), "The optional HTTPS role contract did not remain restricted.");

    private sealed class HttpsFactory(string connectionString, HttpsA2Proof proof, HttpsCommitResponse commitProbe) : WebApplicationFactory<global::Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            var repository = typeof(HttpsA2Cases).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(attribute => attribute.Key == "RepositoryRoot").Value!;
            builder.UseContentRoot(Path.GetFullPath(Path.Combine(repository, "src", "MegaMaintenance.Api")));
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:PostgreSql"] = connectionString }));
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IDataProtectionProvider, EphemeralDataProtectionProvider>());
                services.AddSingleton(proof);
                services.AddSingleton(commitProbe);
                services.AddSingleton<IStartupFilter, ProbeEndpoint>();
            });
        }
    }

    private sealed class ProbeEndpoint : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapPost(ProbePath, ExecuteAsync).RequireAuthorization("SessionOnly");
                endpoints.MapPost(HttpsCommitCases.ProbePath, CommitAsync).RequireAuthorization("SessionOnly");
            });
        };

        private static async Task<IResult> CommitAsync(HttpContext http, IAntiforgery antiforgery, HttpsCommitResponse probe) =>
            await ValidateAsync(http, antiforgery) ? await probe.ExecuteNextAsync(http) : Results.BadRequest();

        private static async Task<IResult> ExecuteAsync(HttpContext http, IAntiforgery antiforgery, HttpsA2Proof proof)
        {
            if (!await ValidateAsync(http, antiforgery))
                return Results.BadRequest();

            return await proof.TryVerifyAsync(http) ? Results.NoContent() : Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        private static async Task<bool> ValidateAsync(HttpContext http, IAntiforgery antiforgery)
        {
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                await antiforgery.ValidateRequestAsync(http);
                return true;
            }
            catch (AntiforgeryValidationException)
            {
                return false;
            }
        }
    }
}
