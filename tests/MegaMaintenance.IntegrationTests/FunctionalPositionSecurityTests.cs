using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class FunctionalPositionSecurityTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatementGuardsProtectEmptyAndPopulatedTablesIncludingNoOps(bool populated)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var id = populated ? await store.InsertAsync("original") : Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        foreach (var sql in new[]
        {
            """UPDATE maintenance."FunctionalPositions" SET "Id"=gen_random_uuid(),"TerminalId"=gen_random_uuid(),"CreatedAtUtc"=CURRENT_TIMESTAMP""",
            """UPDATE maintenance."FunctionalPositions" SET "Id"="Id" WHERE false""",
            """UPDATE maintenance."FunctionalPositions" SET "Id"="Id" """,
            """DELETE FROM maintenance."FunctionalPositions" WHERE true""",
            """DELETE FROM maintenance."FunctionalPositions" WHERE false""",
            """UPDATE maintenance."FunctionalPositionRevisions" SET "DisplayName"='changed',"TagNumber"='changed',"RecordedAtUtc"=CURRENT_TIMESTAMP""",
            """UPDATE maintenance."FunctionalPositionRevisions" SET "TerminalId"=gen_random_uuid(),"PositionId"=gen_random_uuid(),"RevisionNumber"=99,"PreviousRevisionNumber"=98""",
            """UPDATE maintenance."FunctionalPositionRevisions" SET "TagNumber"="TagNumber" WHERE false""",
            """UPDATE maintenance."FunctionalPositionRevisions" SET "TagNumber"="TagNumber" """,
            """DELETE FROM maintenance."FunctionalPositionRevisions" """,
            """DELETE FROM maintenance."FunctionalPositionRevisions" WHERE false""",
            // Include referencing table so FK preflight cannot mask the header's TRUNCATE trigger.
            """TRUNCATE maintenance."FunctionalPositions",maintenance."FunctionalPositionRevisions",maintenance."AssetInstallations" """,
            """TRUNCATE maintenance."FunctionalPositionRevisions",maintenance."AssetInstallations" """
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.True(error.SqlState == "42501", sql + ": " + error.MessageText);
        }
        Assert.Equal(populated, await store.ExistsAsync(id));
        var rows = await store.ReadAsync(id);
        if (populated) Assert.Equal("original", Assert.Single(rows).TagNumber);
        else Assert.Empty(rows);
    }

    [Theory]
    [InlineData("SELECT * FROM maintenance.\"FunctionalPositions\"")]
    [InlineData("SELECT * FROM maintenance.\"FunctionalPositionRevisions\"")]
    [InlineData("INSERT INTO maintenance.\"FunctionalPositions\" VALUES(gen_random_uuid(),gen_random_uuid(),CURRENT_TIMESTAMP)")]
    [InlineData("INSERT INTO maintenance.\"FunctionalPositionRevisions\" VALUES(gen_random_uuid(),gen_random_uuid(),1,NULL,'forged',NULL,CURRENT_TIMESTAMP)")]
    [InlineData("UPDATE maintenance.\"FunctionalPositions\" SET \"CreatedAtUtc\"=CURRENT_TIMESTAMP")]
    [InlineData("UPDATE maintenance.\"FunctionalPositionRevisions\" SET \"DisplayName\"='forged'")]
    [InlineData("DELETE FROM maintenance.\"FunctionalPositions\"")]
    [InlineData("DELETE FROM maintenance.\"FunctionalPositionRevisions\"")]
    [InlineData("TRUNCATE maintenance.\"FunctionalPositions\",maintenance.\"FunctionalPositionRevisions\"")]
    [InlineData("TRUNCATE maintenance.\"FunctionalPositionRevisions\"")]
    [InlineData("SELECT maintenance.functional_positions_reject_mutation()")]
    [InlineData("SELECT maintenance.functional_position_revision_insert()")]
    [InlineData("SELECT maintenance.functional_position_require_initial_revision()")]
    [InlineData("ALTER TABLE maintenance.\"FunctionalPositions\" DISABLE TRIGGER ALL")]
    [InlineData("ALTER TABLE maintenance.\"FunctionalPositionRevisions\" DISABLE TRIGGER ALL")]
    [InlineData("DROP TRIGGER functional_positions_require_initial_revision ON maintenance.\"FunctionalPositions\"")]
    [InlineData("SET ROLE mega_tests")]
    [InlineData("SET ROLE mega_location_history_writer")]
    [InlineData("SET session_replication_role=replica")]
    [InlineData("CREATE FUNCTION maintenance.position_forgery() RETURNS integer LANGUAGE sql AS 'SELECT 1'")]
    [InlineData("CREATE TEMP TABLE position_fake(id uuid); CREATE TRIGGER position_fake_guard AFTER INSERT ON position_fake FOR EACH ROW EXECUTE FUNCTION maintenance.functional_position_require_initial_revision()")]
    public async Task ActualRuntimeCannotReadWriteExecuteOrEscalate(string sql)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using (var owner = await store.OpenAsync())
            await HistoryTestSupport.ExecuteAsync(owner, "GRANT USAGE ON SCHEMA maintenance TO mega_history_runtime");
        await using var runtime = await store.OpenAsync(runtime: true);
        await using var command = new NpgsqlCommand(sql, runtime);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
    }

    [Fact]
    public async Task CatalogProvesDeferredGuardRestrictedRuntimeAndUnchangedHistoryWriter()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT current_user='mega_tests',
                NOT (SELECT rolsuper OR rolcreaterole FROM pg_roles WHERE rolname=current_user),
                NOT pg_has_role('mega_history_runtime',current_user,'MEMBER'),
                NOT has_schema_privilege('mega_history_runtime','maintenance','CREATE'),
                NOT has_table_privilege('mega_history_runtime','maintenance."FunctionalPositions"','SELECT,INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER'),
                NOT has_table_privilege('mega_history_runtime','maintenance."FunctionalPositionRevisions"','SELECT,INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER'),
                NOT has_table_privilege('mega_location_history_writer','maintenance."FunctionalPositions"','SELECT,INSERT,UPDATE,DELETE,TRUNCATE'),
                NOT has_table_privilege('mega_location_history_writer','maintenance."FunctionalPositionRevisions"','SELECT,INSERT,UPDATE,DELETE,TRUNCATE'),
                NOT pg_has_role('mega_history_runtime','mega_location_history_writer','MEMBER'),
                (SELECT count(*)=1 FROM pg_trigger WHERE tgrelid='maintenance."FunctionalPositions"'::regclass
                    AND tgname='functional_positions_require_initial_revision' AND tgdeferrable AND tginitdeferred AND tgenabled='O'),
                NOT EXISTS (SELECT 1 FROM pg_class c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) a
                    WHERE c.oid IN ('maintenance."FunctionalPositions"'::regclass,'maintenance."FunctionalPositionRevisions"'::regclass)
                        AND (a.grantee<>c.relowner OR pg_get_userbyid(c.relowner)<>'mega_tests')),
                (SELECT pg_get_userbyid(nspowner)<>'mega_history_runtime' FROM pg_namespace WHERE nspname='maintenance')
            """, connection);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            for (var i = 0; i < reader.FieldCount; i++) Assert.True(reader.GetBoolean(i), "Position ACL check " + i);
        }
        command.CommandText = """
            SELECT NOT p.prosecdef,p.provolatile='v',p.proconfig=ARRAY['search_path=pg_catalog, pg_temp'],
                NOT has_function_privilege('mega_history_runtime',p.oid,'EXECUTE'),
                pg_get_userbyid(p.proowner)='mega_tests',
                NOT EXISTS(SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a WHERE a.grantee<>p.proowner)
            FROM pg_proc p WHERE p.oid IN ('maintenance.functional_positions_reject_mutation()'::regprocedure,
                'maintenance.functional_position_revision_insert()'::regprocedure,'maintenance.functional_position_require_initial_revision()'::regprocedure)
            """;
        await using var functions = await command.ExecuteReaderAsync();
        var count = 0;
        while (await functions.ReadAsync())
        {
            for (var i = 0; i < functions.FieldCount; i++) Assert.True(functions.GetBoolean(i));
            count++;
        }
        Assert.Equal(3, count);
    }

    [Theory]
    [InlineData(false, "Id")]
    [InlineData(false, "TerminalId")]
    [InlineData(false, "CreatedAtUtc")]
    [InlineData(true, "TerminalId")]
    [InlineData(true, "PositionId")]
    [InlineData(true, "RevisionNumber")]
    [InlineData(true, "PreviousRevisionNumber")]
    [InlineData(true, "DisplayName")]
    [InlineData(true, "TagNumber")]
    [InlineData(true, "RecordedAtUtc")]
    public async Task EfRejectsEveryPersistedPropertyMutation(bool revision, string field)
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = await store.InsertAsync("original");
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        object entity = revision
            ? await context.FunctionalPositionRevisions.SingleAsync(row => row.PositionId == id)
            : await context.FunctionalPositions.SingleAsync(row => row.Id == id);
        var property = context.Entry(entity).Property(field);
        object changed = field switch
        {
            "Id" or "TerminalId" or "PositionId" => Guid.NewGuid(),
            "CreatedAtUtc" or "RecordedAtUtc" => DateTime.UtcNow.AddDays(1),
            "RevisionNumber" or "PreviousRevisionNumber" => 99L,
            _ => "Changed"
        };
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            property.CurrentValue = changed;
            await context.SaveChangesAsync();
        });
        context.ChangeTracker.Clear();
        Assert.Equal("original", Assert.Single(await store.ReadAsync(id)).TagNumber);
    }

    [Fact]
    public async Task TemporaryTablesSearchPathAndFakeActorCannotSupplyAMissingRealRevision()
    {
        await using var store = await PositionTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var header = store.Header(connection, id);
        await header.ExecuteNonQueryAsync();
        await using var spoof = new NpgsqlCommand("""
            SET LOCAL search_path=pg_temp;
            SET LOCAL app.user_id='00000000-0000-0000-0000-000000000001';
            CREATE TEMP TABLE "FunctionalPositionRevisions"("TerminalId" uuid,"PositionId" uuid,"RevisionNumber" bigint);
            INSERT INTO "FunctionalPositionRevisions" VALUES(@terminal,@id,1);
            """, connection);
        spoof.Parameters.AddWithValue("terminal", store.TerminalId);
        spoof.Parameters.AddWithValue("id", id);
        await spoof.ExecuteNonQueryAsync();
        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal("CK_FunctionalPositions_InitialRevision", error.ConstraintName);
        Assert.False(await store.ExistsAsync(id));
    }
}
