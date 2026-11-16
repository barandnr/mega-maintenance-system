using System.Net;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationQueryTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task RecursiveForestAncestorsSubtreesAndPathsKeepTerminalBoundaries()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var chain = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToArray();
        var names = new[] { "Sentetik Alan / A", "Bölge İı", "Pano 🔧", "Bölüm 日本語", "Montaj E" };
        for (var index = 0; index < chain.Length; index++)
            await store.InsertAsync(chain[index], index == 0 ? null : chain[index - 1], name: names[index]);
        var otherRoot = Guid.NewGuid();
        var otherChild = Guid.NewGuid();
        await store.InsertAsync(otherRoot, name: names[0]);
        await store.InsertAsync(otherChild, otherRoot, name: "Kısa dal");
        var foreignRoot = Guid.NewGuid();
        var foreignChild = Guid.NewGuid();
        await store.InsertAsync(foreignRoot, terminalId: store.OtherTerminalId);
        await store.InsertAsync(foreignChild, foreignRoot, store.OtherTerminalId);

        var forest = await ReadTree(store, store.TerminalId, null);
        Assert.Equal(7, forest.Length);
        Assert.Equal(2, forest.Count(row => row.Ids.Length == 1));
        var deepest = Assert.Single(forest, row => row.Id == chain[^1]);
        Assert.Equal(chain, deepest.Ids);
        Assert.Equal(names, deepest.Names); // Names containing "/" remain separate identity-bearing components.
        Assert.Equal(2, Assert.Single(forest, row => row.Id == otherChild).Ids.Length);
        Assert.DoesNotContain(forest, row => row.Id == foreignRoot || row.Id == foreignChild);

        var subtree = await ReadTree(store, store.TerminalId, chain[1]);
        Assert.Equal(4, subtree.Length);
        Assert.Equal(chain[1..], Assert.Single(subtree, row => row.Id == chain[^1]).Ids);
        Assert.Empty(await ReadTree(store, store.TerminalId, foreignRoot));
        Assert.Empty(await ReadTree(store, store.OtherTerminalId, chain[0]));
        Assert.Equal(2, (await ReadTree(store, store.OtherTerminalId, null)).Length);

        await using var connection = await store.OpenAsync();
        await using var ancestors = new NpgsqlCommand("""
            WITH RECURSIVE parents AS (
                SELECT "Id", "TerminalId", "ParentId", 0 AS depth FROM maintenance."Locations"
                WHERE "Id" = @leaf AND "TerminalId" = @terminal
                UNION ALL
                SELECT p."Id", p."TerminalId", p."ParentId", c.depth + 1
                FROM maintenance."Locations" p JOIN parents c
                  ON p."Id" = c."ParentId" AND p."TerminalId" = c."TerminalId"
                WHERE p."TerminalId" = @terminal
            ) CYCLE "Id" SET is_cycle USING visited
            SELECT "Id" FROM parents WHERE NOT is_cycle ORDER BY depth DESC
            """, connection);
        ancestors.Parameters.AddWithValue("leaf", chain[^1]);
        ancestors.Parameters.AddWithValue("terminal", store.TerminalId);
        await using var reader = await ancestors.ExecuteReaderAsync();
        var path = new List<Guid>();
        while (await reader.ReadAsync()) path.Add(reader.GetGuid(0));
        Assert.Equal(chain, path);
        await reader.CloseAsync();

        await using var scope = store.Factory.Services.CreateAsyncScope();
        var locations = scope.ServiceProvider.GetRequiredService<MaintenanceContext>().Locations;
        var scoped = locations.Where(location => location.TerminalId == store.TerminalId);
        Assert.Equal(7, await scoped.CountAsync());
        var page = await scoped.OrderBy(location => location.Id).Skip(1).Take(3).ToArrayAsync();
        Assert.Equal(3, page.Length);
        Assert.All(page, location => Assert.Equal(store.TerminalId, location.TerminalId));
    }

    [Fact]
    public async Task PersistedLocationsDoNotCreateIdentityGrantsOrProductionBusinessEndpoints()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var configuration = DataProtectionTests.CreateKeyConfiguration("valid");
        await using var factory = new AuthApiFactory(database.ConnectionString, environment: "Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        using var browser = new ApiBrowser(factory);
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityStorageContext>();
        var users = await identity.Users.CountAsync();
        var roles = await identity.Roles.CountAsync();
        var assignments = await identity.UserRoles.CountAsync();
        var sessions = await identity.UserSessions.CountAsync();
        var locationId = Guid.NewGuid();
        await store.InsertAsync(locationId);
        Assert.Equal(users, await identity.Users.CountAsync());
        Assert.Equal(roles, await identity.Roles.CountAsync());
        Assert.Equal(assignments, await identity.UserRoles.CountAsync());
        Assert.Equal(sessions, await identity.UserSessions.CountAsync());
        Assert.Equal(7, factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.Count);
        var paths = new[] { "/api/locations", "/api/locations/" + locationId, "/api/terminals/" + store.TerminalId + "/locations" };
        foreach (var path in paths)
        {
            using var anonymous = await browser.Send(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        using var login = await browser.Login(user.UserName);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        foreach (var path in paths)
        {
            using var denied = await browser.Send(HttpMethod.Get, path);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
        using var session = await browser.Send(HttpMethod.Get, "/api/auth/session");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        var services = scope.ServiceProvider;
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(new("synthetic.location.read")));
        Assert.Null(await services.GetRequiredService<IAuthorizationEvidenceReader>().ReadAsync(user.Id, locationId));
        Assert.False((await services.GetRequiredService<IOperationAuthorizer>().AuthorizeAsync(new(
            new(user.Id, AccountKind.Customer, true, true), new("synthetic.location.read"), locationId))).IsAllowed);
    }

    private static async Task<(Guid Id, Guid[] Ids, string[] Names)[]> ReadTree(LocationTestStore store, Guid terminal, Guid? root)
    {
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            WITH RECURSIVE tree AS (
                SELECT "Id", "TerminalId", "ParentId", ARRAY["Id"] AS ids, ARRAY["DisplayName"] AS names
                FROM maintenance."Locations" WHERE "TerminalId" = @terminal
                  AND ((@root IS NULL AND "ParentId" IS NULL) OR "Id" = @root)
                UNION ALL
                SELECT child."Id", child."TerminalId", child."ParentId", parent.ids || child."Id", parent.names || child."DisplayName"
                FROM maintenance."Locations" child JOIN tree parent
                  ON child."ParentId" = parent."Id" AND child."TerminalId" = parent."TerminalId"
                WHERE child."TerminalId" = @terminal
            ) CYCLE "Id" SET is_cycle USING visited
            SELECT "Id", ids, names FROM tree WHERE NOT is_cycle ORDER BY ids
            """, connection);
        command.Parameters.AddWithValue("terminal", terminal);
        command.Parameters.Add(LocationTestStore.Parameter("root", NpgsqlTypes.NpgsqlDbType.Uuid, root is null ? DBNull.Value : root.Value));
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<(Guid, Guid[], string[])>();
        while (await reader.ReadAsync()) rows.Add((reader.GetGuid(0), reader.GetFieldValue<Guid[]>(1), reader.GetFieldValue<string[]>(2)));
        return [.. rows];
    }
}
