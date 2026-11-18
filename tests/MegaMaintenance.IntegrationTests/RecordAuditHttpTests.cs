using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Terminals;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RecordAuditHttpTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("createdByAccountId")]
    [InlineData("role")]
    [InlineData("createdAt")]
    [InlineData("verifiedBy")]
    [InlineData("internalNote")]
    [InlineData("customerPrivateText")]
    public async Task RealA2CookieSuppliesActorAndBodyCannotSupplyActorRoleTimeVerificationOrAuditPayload(string field)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await store.GrantSyntheticApiMutationAsync();
        // Test assembly only. Production Program still has exactly seven auth/health routes and no business access.
        await using var factory = new AuthApiFactory(store.ConnectionString).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, ProvenanceTestEndpoint>()));
        using var browser = new ApiBrowser(factory);
        using var login = await browser.Login(store.Session.User.UserName);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var auditsBefore = (await store.AuditsAsync()).Length;
        var other = await SessionTestAccounts.CreateAsync(store.Factory.Services);
        var forgedValue = field switch
        {
            "createdByAccountId" or "verifiedBy" => other.Id.ToString(),
            "role" => "Admin",
            "createdAt" => "2000-01-01T00:00:00Z",
            _ => "synthetic-private-secret-sentinel"
        };
        var forged = new Dictionary<string, string> { ["name"] = "Synthetic rejected record", [field] = forgedValue };
        using var denied = await browser.Send(HttpMethod.Post, "/synthetic-b27-record", await browser.Token(), JsonContent.Create(forged));
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Equal(auditsBefore, (await store.AuditsAsync()).Length);
        using var accepted = await browser.Send(HttpMethod.Post, "/synthetic-b27-record", await browser.Token(),
            JsonContent.Create(new { name = "Synthetic accepted record" }));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var id = await accepted.Content.ReadFromJsonAsync<Guid>();
        var responsibility = Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id);
        Assert.Equal(store.Session.User.Id, responsibility.CreatedByAccountId);
        Assert.All((await store.AuditsAsync()).Where(row => row.TargetTerminalId == id), row => Assert.Equal(store.Session.User.Id, row.ActorAccountId));
        var evidence = JsonSerializer.Serialize(await store.AuditsAsync());
        Assert.DoesNotContain("synthetic-private-secret-sentinel", evidence, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic accepted record", evidence, StringComparison.Ordinal);
        Assert.DoesNotContain(store.Session.SessionId.ToString(), evidence, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("no-http")]
    [InlineData("http")]
    [InlineData("anonymous")]
    [InlineData("wrong-scheme")]
    [InlineData("no-session-user")]
    [InlineData("mismatch")]
    [InlineData("missing-session")]
    [InlineData("empty-session")]
    public async Task ActorContextRequiresServerValidatedA2Evidence(string invalid)
    {
        await using var factory = new AuthApiFactory(database.ConnectionString);
        await using var scope = factory.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var account = Guid.NewGuid();
        var session = invalid == "empty-session" ? Guid.Empty : Guid.NewGuid();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, account.ToString()), new(ClaimTypes.Role, "Admin") };
        if (invalid != "missing-session") claims.Add(new Claim("mega:session", session.ToString()));
        var http = new DefaultHttpContext();
        http.Request.Scheme = invalid == "http" ? "http" : "https";
        http.User = new ClaimsPrincipal(new ClaimsIdentity(claims, invalid == "anonymous" ? null : invalid == "wrong-scheme" ? "Other" : "MegaSession"));
        if (invalid != "no-session-user") http.Items["MegaSessionUser"] = new SessionUser(invalid == "mismatch" ? Guid.NewGuid() : account, "Synthetic account");
        accessor.HttpContext = invalid == "no-http" ? null : http;
        Assert.Null(scope.ServiceProvider.GetRequiredService<IRecordActorContext>().Current);
    }

    private sealed class ProvenanceTestEndpoint : IStartupFilter
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapPost("/synthetic-b27-record", CreateAsync).RequireAuthorization("SessionOnly"));
        };

        private static async Task<IResult> CreateAsync(HttpContext http, IAntiforgery antiforgery, MaintenanceContext context, RecordAuditTransaction unit)
        {
            await antiforgery.ValidateRequestAsync(http);
            CreateRecord? body;
            try { body = await http.Request.ReadFromJsonAsync<CreateRecord>(Json); }
            catch (JsonException) { return Results.BadRequest(); }
            if (body is null || string.IsNullOrWhiteSpace(body.Name)) return Results.BadRequest();
            var id = Guid.NewGuid();
            await unit.ExecuteAsync(async _ =>
            {
                await RecordAuditRuntimeTests.AssertApiRoleAsync((Npgsql.NpgsqlConnection)context.Database.GetDbConnection());
                context.Terminals.Add(Terminal.Create(id, body.Name, TimeProvider.System));
            });
            return Results.Ok(id);
        }

        private sealed record CreateRecord(string Name);
    }
}
