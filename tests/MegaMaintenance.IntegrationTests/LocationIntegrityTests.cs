using System.Data;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationIntegrityTests(IdentityDatabaseFixture database)
{
    public static IEnumerable<object[]> BlankNames()
    {
        yield return [""];
        foreach (var character in Enumerable.Range(0, char.MaxValue + 1).Select(value => (char)value).Where(char.IsWhiteSpace))
            yield return [new string(character, 3)];
        yield return [" \t\r\n\u0085\u00A0\u1680\u2003\u2028\u202F\u205F\u3000"];
    }

    [Theory]
    [MemberData(nameof(BlankNames))]
    public async Task DatabaseRejectsUnicodeWhitespaceWithoutDomainValidation(string name)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.InsertAsync(Guid.NewGuid(), name: name));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("CK_Locations_DisplayName", error.ConstraintName);
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData("empty-id", "23514")]
    [InlineData("empty-terminal", "23514")]
    [InlineData("empty-parent", "23514")]
    [InlineData("self-parent", "23514")]
    [InlineData("missing-parent", "23503")]
    [InlineData("missing-terminal", "23503")]
    [InlineData("foreign-parent", "23503")]
    [InlineData("null-id", "23502")]
    [InlineData("null-terminal", "23502")]
    [InlineData("null-name", "23502")]
    [InlineData("null-time", "23502")]
    public async Task InvalidKeysRequiredValuesAndTerminalMismatchAreRejectedByPostgres(string invalid, string sqlState)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        var foreignParent = Guid.NewGuid();
        await store.InsertAsync(foreignParent, terminalId: store.OtherTerminalId);
        object parent = invalid switch
        {
            "empty-parent" => Guid.Empty,
            "self-parent" => id,
            "missing-parent" => Guid.NewGuid(),
            "foreign-parent" => foreignParent,
            _ => DBNull.Value
        };
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.InsertRawAsync(
            invalid == "empty-id" ? Guid.Empty : invalid == "null-id" ? DBNull.Value : id,
            invalid == "empty-terminal" ? Guid.Empty : invalid == "null-terminal" ? DBNull.Value :
                invalid == "missing-terminal" ? Guid.NewGuid() : store.TerminalId,
            parent, invalid == "null-name" ? DBNull.Value : "Synthetic",
            invalid == "null-time" ? DBNull.Value : DateTime.UtcNow));
        Assert.Equal(sqlState, error.SqlState);
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData("Sentetik İıŞşĞğ")]
    [InlineData(" \u00A0日本語 🔧\u3000 ")]
    [InlineData("e\u0301")]
    [InlineData("\u200B")]
    public async Task MultipleRootsDuplicateSiblingsAndUtcValuesRoundTrip(string name)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        Assert.Empty(await store.ReadAsync()); // Terminal creation does not seed an artificial root.
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var root = Location.Create(Guid.NewGuid(), store.TerminalId, null, name, TimeProvider.System);
        var other = Location.Create(Guid.NewGuid(), store.TerminalId, null, name, TimeProvider.System);
        var first = Location.Create(Guid.NewGuid(), store.TerminalId, root.Id, name, TimeProvider.System);
        var second = Location.Create(Guid.NewGuid(), store.TerminalId, root.Id, name, TimeProvider.System);
        await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            context.AddRange(root, other, first, second);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        context.ChangeTracker.Clear();
        var rows = await context.Locations.Where(location => location.TerminalId == store.TerminalId).ToArrayAsync();
        Assert.Equal(4, rows.Length);
        Assert.Equal(2, rows.Count(location => location.ParentId is null));
        Assert.Equal(2, rows.Count(location => location.ParentId == root.Id));
        Assert.All(rows, row => Assert.Equal(name, row.DisplayName));
        var read = Assert.Single(rows, row => row.Id == first.Id);
        Assert.Equal(first.CreatedAtUtc, read.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, read.CreatedAtUtc.Kind);
    }

    [Fact]
    public async Task NamesHaveNoImplicitMaximumAndPrimaryKeysAreUnique()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        var name = new string('Ş', 10000);
        await store.InsertAsync(id, name: name);
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.InsertAsync(id));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        Assert.Equal(name, (await scope.ServiceProvider.GetRequiredService<MaintenanceContext>()
            .Locations.SingleAsync(location => location.Id == id)).DisplayName);
    }

    [Theory]
    [InlineData(IsolationLevel.ReadCommitted)]
    [InlineData(IsolationLevel.RepeatableRead)]
    [InlineData(IsolationLevel.ReadUncommitted)]
    public async Task UnsupportedIsolationRejectsDirectInsertAndUpdate(IsolationLevel isolation)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id);
        var before = await store.ReadAsync();
        var insert = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(
            """INSERT INTO maintenance."Locations" ("Id","TerminalId","DisplayName","CreatedAtUtc") VALUES (@id,@terminal,'Synthetic',CURRENT_TIMESTAMP)""",
            isolation, LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, Guid.NewGuid()),
            LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId)));
        var update = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(
            """UPDATE maintenance."Locations" SET "ParentId" = NULL WHERE "Id" = @id""", isolation,
            LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id)));
        Assert.Equal("25000", insert.SqlState);
        Assert.Equal("25000", update.SqlState);
        Assert.Equal(before, await store.ReadAsync());
    }

    [Theory]
    [InlineData("Id")]
    [InlineData("TerminalId")]
    [InlineData("CreatedAtUtc")]
    public async Task IdentityTerminalAndTimeCannotBeChangedEvenByDirectSql(string field)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id);
        var before = await store.ReadAsync();
        var sql = field switch
        {
            "Id" => """UPDATE maintenance."Locations" SET "Id" = @value WHERE "Id" = @id""",
            "TerminalId" => """UPDATE maintenance."Locations" SET "TerminalId" = @value WHERE "Id" = @id""",
            _ => """UPDATE maintenance."Locations" SET "CreatedAtUtc" = @value WHERE "Id" = @id"""
        };
        var value = field == "CreatedAtUtc"
            ? LocationTestStore.Parameter("value", NpgsqlDbType.TimestampTz, DateTime.UtcNow)
            : LocationTestStore.Parameter("value", NpgsqlDbType.Uuid, field == "TerminalId" ? store.OtherTerminalId : Guid.NewGuid());
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(sql, IsolationLevel.Serializable,
            LocationTestStore.Parameter("id", NpgsqlDbType.Uuid, id), value));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("CK_Locations_Immutable", error.ConstraintName);
        Assert.Equal(before, await store.ReadAsync());
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var persisted = await context.Locations.SingleAsync(location => location.Id == id);
        Assert.Equal(store.TerminalId, persisted.TerminalId);
        Assert.Equal(new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc), persisted.CreatedAtUtc);
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            context.Entry(persisted).Property(field).CurrentValue = value.Value;
            await context.SaveChangesAsync();
        });
    }

    [Theory]
    [InlineData("DELETE")]
    [InlineData("TRUNCATE")]
    public async Task RemovalCommandsAreRejectedBeforeAnyDataCanBeRemoved(string operation)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        await store.InsertAsync(Guid.NewGuid());
        var before = await store.ReadAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(
            operation == "DELETE" ? """DELETE FROM maintenance."Locations" WHERE "TerminalId" = @terminal"""
                : """TRUNCATE maintenance."Locations",maintenance."LocationRevisions",maintenance."AssetInstallations" """, IsolationLevel.Serializable,
            LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId)));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        Assert.Equal(before, await store.ReadAsync());
    }

    [Theory]
    [InlineData("single-update")]
    [InlineData("multi-update")]
    [InlineData("multi-insert")]
    [InlineData("multi-statement")]
    [InlineData("hostile-search-path")]
    public async Task CyclesAreRejectedForTheWholeStatementAndDoNotLeavePartialChanges(string scenario)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        if (scenario != "multi-insert")
        {
            await store.InsertAsync(a);
            await store.InsertAsync(b, scenario is "multi-update" or "multi-statement" ? null : a);
            await store.InsertAsync(c, b);
        }
        var before = await store.ReadAsync();
        var sql = scenario switch
        {
            "multi-statement" => """
                UPDATE maintenance."Locations" SET "ParentId" = @c WHERE "Id" = @a;
                UPDATE maintenance."Locations" SET "ParentId" = @a WHERE "Id" = @b
                """,
            "multi-insert" => """
                INSERT INTO maintenance."Locations" ("Id","TerminalId","ParentId","DisplayName","CreatedAtUtc")
                VALUES (@a,@terminal,@b,'Synthetic A',CURRENT_TIMESTAMP),(@b,@terminal,@a,'Synthetic B',CURRENT_TIMESTAMP)
                """,
            "multi-update" => """
                UPDATE maintenance."Locations" SET "ParentId" = CASE WHEN "Id" = @a THEN @b ELSE @a END
                WHERE "TerminalId" = @terminal AND "Id" IN (@a,@b)
                """,
            "hostile-search-path" => """
                SET LOCAL search_path = pg_temp;
                CREATE TEMP TABLE "Locations" ("Id" uuid,"TerminalId" uuid,"ParentId" uuid);
                CREATE TEMP TABLE location_changed_rows ("Id" uuid,"TerminalId" uuid);
                UPDATE maintenance."Locations" SET "ParentId" = @c WHERE "Id" = @a
                """,
            _ => """UPDATE maintenance."Locations" SET "ParentId" = @c WHERE "Id" = @a"""
        };
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(sql, IsolationLevel.Serializable,
            LocationTestStore.Parameter("a", NpgsqlDbType.Uuid, a), LocationTestStore.Parameter("b", NpgsqlDbType.Uuid, b),
            LocationTestStore.Parameter("c", NpgsqlDbType.Uuid, c),
            LocationTestStore.Parameter("terminal", NpgsqlDbType.Uuid, store.TerminalId)));
        Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        Assert.Equal("CK_Locations_Acyclic", error.ConstraintName);
        Assert.Equal(before, await store.ReadAsync());
    }

    [Fact]
    public async Task ValidSubtreeReparentAndPromotionKeepIdentitiesAndDescendants()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var root = Guid.NewGuid();
        var otherRoot = Guid.NewGuid();
        var child = Guid.NewGuid();
        var descendant = Guid.NewGuid();
        await store.InsertAsync(root);
        await store.InsertAsync(otherRoot);
        await store.InsertAsync(child, root);
        await store.InsertAsync(descendant, child);
        await store.ReparentAsync(child, otherRoot);
        Assert.Contains((child, (Guid?)otherRoot), await store.ReadAsync());
        Assert.Contains((descendant, (Guid?)child), await store.ReadAsync());
        await store.ReparentAsync(child, null);
        Assert.Contains((child, (Guid?)null), await store.ReadAsync());
        Assert.Contains((descendant, (Guid?)child), await store.ReadAsync());
        // These are DB-invariant tests, not production rename/reparent workflows.
    }

    [Fact]
    public async Task InstalledForeignKeysAndTriggerFunctionsKeepTheirSecurityProperties()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using (var command = new NpgsqlCommand("""
            SELECT conname, confmatchtype::text, confdeltype::text
            FROM pg_catalog.pg_constraint
            WHERE conrelid = 'maintenance."Locations"'::regclass AND contype = 'f'
            """, connection))
        {
            await using var reader = await command.ExecuteReaderAsync();
            var count = 0;
            while (await reader.ReadAsync())
            {
                Assert.Equal("s", reader.GetString(1)); // MATCH SIMPLE permits terminal-level roots.
                Assert.Equal("r", reader.GetString(2)); // RESTRICT; no cascading removal or SET NULL.
                count++;
            }
            Assert.Equal(2, count);
        }
        await using var functions = new NpgsqlCommand("""
            SELECT p.prosecdef, p.provolatile::text, p.proconfig
            FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = 'maintenance' AND p.proname IN
              ('location_require_serializable','location_keep_identity','location_reject_cycle','location_forbid_removal')
            """, connection);
        await using var functionReader = await functions.ExecuteReaderAsync();
        var functionCount = 0;
        while (await functionReader.ReadAsync())
        {
            Assert.False(functionReader.GetBoolean(0)); // Invoker rights; no implicit privilege escalation.
            Assert.Equal("v", functionReader.GetString(1));
            Assert.Contains("search_path=pg_catalog, pg_temp", functionReader.GetFieldValue<string[]>(2));
            functionCount++;
        }
        Assert.Equal(4, functionCount);
    }

    [Fact]
    public void LocationModelAndMigrationAreAdditiveAndRollbackRemainsClosed()
    {
        using var context = new MaintenanceDesignFactory().CreateDbContext([]);
        var entity = context.Model.FindEntityType(typeof(Location))!;
        Assert.Equal(["CreatedAtUtc", "DisplayName", "Id", "ParentId", "TerminalId"], entity.GetProperties().Select(property => property.Name).Order());
        Assert.True(entity.FindProperty("ParentId")!.IsNullable);
        Assert.All(entity.GetProperties().Where(property => property.Name != "ParentId"), property => Assert.False(property.IsNullable));
        Assert.Null(entity.FindProperty("DisplayName")!.GetMaxLength());
        Assert.Equal(2, entity.GetForeignKeys().Count());
        Assert.All(entity.GetForeignKeys(), key => Assert.Equal(DeleteBehavior.Restrict, key.DeleteBehavior));
        Assert.Contains(entity.GetKeys(), key => key.Properties.Select(property => property.Name).SequenceEqual(["TerminalId", "Id"]));
        var assembly = context.GetService<IMigrationsAssembly>();
        const string migrationId = "20261116132335_AddTerminalLocations";
        var migration = assembly.CreateMigration(assembly.Migrations[migrationId], context.Database.ProviderName!);
        Assert.Equal("Locations", Assert.Single(migration.UpOperations.OfType<CreateTableOperation>()).Name);
        Assert.Single(migration.UpOperations.OfType<CreateIndexOperation>());
        Assert.Single(migration.UpOperations.OfType<SqlOperation>());
        Assert.Equal(3, migration.UpOperations.Count);
        var script = context.GetService<IMigrator>().GenerateScript(fromMigration: "20261116115544_InitialMaintenanceCore", toMigration: migrationId);
        Assert.DoesNotContain("AspNet", script, StringComparison.Ordinal);
        Assert.DoesNotContain("UserSessions", script, StringComparison.Ordinal);
        Assert.DoesNotContain("ALTER TABLE maintenance.\"Terminals\"", script, StringComparison.Ordinal);
        Assert.Throws<NotSupportedException>(() => context.GetService<IMigrator>().GenerateScript(fromMigration: migrationId,
            toMigration: "20261116115544_InitialMaintenanceCore"));
    }
}
