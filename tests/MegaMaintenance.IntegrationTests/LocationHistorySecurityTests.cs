using System.Data;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class LocationHistorySecurityTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("INSERT INTO maintenance.\"TerminalLocationHistoryHeads\" VALUES (@terminal,0,gen_random_uuid())")]
    [InlineData("UPDATE maintenance.\"TerminalLocationHistoryHeads\" SET \"LastTreeVersion\"=999")]
    [InlineData("DELETE FROM maintenance.\"TerminalLocationHistoryHeads\"")]
    [InlineData("TRUNCATE maintenance.\"TerminalLocationHistoryHeads\"")]
    [InlineData("INSERT INTO maintenance.\"LocationChangeSets\" VALUES (@terminal,999,gen_random_uuid(),pg_current_xact_id(),CURRENT_TIMESTAMP,2)")]
    [InlineData("UPDATE maintenance.\"LocationChangeSets\" SET \"OriginKind\"=1")]
    [InlineData("DELETE FROM maintenance.\"LocationChangeSets\"")]
    [InlineData("TRUNCATE maintenance.\"LocationChangeSets\"")]
    [InlineData("INSERT INTO maintenance.\"LocationRevisions\" VALUES (@terminal,@id,99,98,1,1,'Forged',NULL,CURRENT_TIMESTAMP,3,NULL,NULL)")]
    [InlineData("UPDATE maintenance.\"LocationRevisions\" SET \"DisplayName\"='Forged'")]
    [InlineData("DELETE FROM maintenance.\"LocationRevisions\"")]
    [InlineData("TRUNCATE maintenance.\"LocationRevisions\"")]
    [InlineData("SELECT * FROM maintenance.location_history_group(@terminal)")]
    [InlineData("SELECT maintenance.location_history_insert()")]
    [InlineData("SELECT maintenance.location_history_update()")]
    [InlineData("ALTER TABLE maintenance.\"Locations\" DISABLE TRIGGER locations_zz_history_update")]
    [InlineData("CREATE OR REPLACE FUNCTION maintenance.location_history_insert() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN NULL; END'")]
    [InlineData("SET ROLE mega_location_history_writer")]
    [InlineData("SET session_replication_role=replica")]
    [InlineData("CREATE ROLE history_unauthorized_role")]
    [InlineData("CREATE FUNCTION maintenance.history_unauthorized_function() RETURNS integer LANGUAGE sql AS 'SELECT 1'")]
    [InlineData("CREATE TEMP TABLE history_fake(\"Id\" uuid); CREATE TRIGGER fake AFTER INSERT ON history_fake REFERENCING NEW TABLE AS history_new_rows FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_history_insert()")]
    public async Task RestrictedRuntimeCannotForgeHistoryOrEscalatePrivileges(string sql)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id);
        await HistoryTestSupport.GrantSyntheticDmlAsync(store);
        await using var connection = new NpgsqlConnection(HistoryTestEnvironment.RuntimeConnection(database.ConnectionString));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("terminal", store.TerminalId);
        command.Parameters.AddWithValue("id", id);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal("42501", error.SqlState);
        Assert.Single(await HistoryTestSupport.RevisionsAsync(store));
        Assert.Equal(1, (await HistoryTestSupport.HeadAsync(store))!.LastTreeVersion);
    }

    [Fact]
    public async Task RuntimeDmlIsCapturedDespiteFakeActorSearchPathAndTemporaryObjects()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await store.InsertAsync(id, name: "Before");
        await HistoryTestSupport.GrantSyntheticDmlAsync(store);
        await using var connection = new NpgsqlConnection(HistoryTestEnvironment.RuntimeConnection(database.ConnectionString));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            SET LOCAL app.user_id='{Guid.NewGuid()}';
            SET LOCAL search_path=pg_temp;
            CREATE TEMP TABLE "Locations" ("Id" uuid,"TerminalId" uuid,"ParentId" uuid);
            CREATE TEMP TABLE history_new_rows ("Id" uuid,"TerminalId" uuid,"DisplayName" text,"ParentId" uuid);
            CREATE TEMP TABLE history_old_rows ("Id" uuid,"TerminalId" uuid,"DisplayName" text,"ParentId" uuid);
            CREATE TEMP TABLE "TerminalLocationHistoryHeads"("TerminalId" uuid,"LastTreeVersion" bigint);
            UPDATE maintenance."Locations" SET "DisplayName"='Captured' WHERE "Id"='{id}';
            """);
        await transaction.CommitAsync();
        var rows = await HistoryTestSupport.RevisionsAsync(store);
        Assert.Equal(["Before", "Captured"], rows.Select(row => row.DisplayName));
        Assert.All(rows, row => { Assert.Null(row.ActorUserId); Assert.Null(row.EffectiveAtUtc); });
    }

    [Fact]
    public async Task SeparateMigrationRuntimeAndFunctionOwnerHaveOnlyTheirRequiredPrivileges()
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        await HistoryTestSupport.GrantSyntheticDmlAsync(store);
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT current_user='mega_tests',
                NOT (SELECT rolsuper OR rolcreaterole FROM pg_roles WHERE rolname=current_user),
                NOT (SELECT rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls
                     FROM pg_roles WHERE rolname='mega_location_history_writer'),
                pg_has_role(current_user,'mega_location_history_writer','SET'),
                NOT pg_has_role(current_user,'mega_location_history_writer','USAGE'),
                NOT pg_has_role('mega_history_runtime','mega_location_history_writer','MEMBER'),
                NOT has_schema_privilege('mega_history_runtime','maintenance','CREATE'),
                NOT has_schema_privilege('mega_location_history_writer','maintenance','CREATE'),
                NOT has_table_privilege('mega_history_runtime','maintenance."LocationRevisions"','INSERT'),
                NOT has_column_privilege('mega_history_runtime','maintenance."TerminalLocationHistoryHeads"','LastTreeVersion','UPDATE'),
                has_column_privilege('mega_location_history_writer','maintenance."TerminalLocationHistoryHeads"','LastTreeVersion','UPDATE'),
                NOT has_table_privilege('mega_location_history_writer','maintenance."Locations"','UPDATE')
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        for (var i = 0; i < reader.FieldCount; i++) Assert.True(reader.GetBoolean(i), "Privilege check " + i);
        await reader.CloseAsync();
        command.CommandText = """
            SELECT p.proname,p.prosecdef,p.provolatile::text,pg_get_userbyid(p.proowner),p.proconfig,
                has_function_privilege('mega_history_runtime',p.oid,'EXECUTE')
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
            WHERE n.nspname='maintenance' AND p.proname IN ('location_history_insert','location_history_update','location_history_group')
            """;
        await using var functions = await command.ExecuteReaderAsync();
        var count = 0;
        while (await functions.ReadAsync())
        {
            Assert.Equal(functions.GetString(0) != "location_history_group", functions.GetBoolean(1));
            Assert.Equal("v", functions.GetString(2));
            Assert.Equal(HistoryTestEnvironment.WriterRole, functions.GetString(3));
            Assert.Contains("search_path=pg_catalog, pg_temp", functions.GetFieldValue<string[]>(4));
            Assert.False(functions.GetBoolean(5));
            count++;
        }
        Assert.Equal(3, count);
        await functions.CloseAsync();
        foreach (var eventType in new[] { 4, 16 }) // PostgreSQL AFTER STATEMENT INSERT / UPDATE trigger bits.
        {
            command.CommandText = """
                SELECT tgname FROM pg_trigger
                WHERE tgrelid='maintenance."Locations"'::regclass AND NOT tgisinternal AND tgtype=@event
                ORDER BY tgname
                """;
            command.Parameters.Clear();
            command.Parameters.AddWithValue("event", eventType);
            await using var triggers = await command.ExecuteReaderAsync();
            var names = new List<string>();
            while (await triggers.ReadAsync()) names.Add(triggers.GetString(0));
            var operation = eventType == 4 ? "insert" : "update";
            Assert.Equal(["locations_" + operation + "_acyclic", "locations_zz_history_" + operation], names);
        }
    }

    [Theory]
    [InlineData("LocationRevisions", "UPDATE", "\"DisplayName\"='Changed'")]
    [InlineData("LocationChangeSets", "UPDATE", "\"OriginKind\"=2")]
    [InlineData("LocationRevisions", "DELETE", "")]
    [InlineData("LocationChangeSets", "DELETE", "")]
    [InlineData("LocationRevisions", "TRUNCATE", "")]
    [InlineData("LocationChangeSets", "TRUNCATE", "")]
    public async Task AppendOnlyTriggersAlsoRejectOrdinaryOwnerDml(string table, string operation, string assignment)
    {
        await using var store = await LocationTestStore.CreateAsync(database.ConnectionString);
        await store.InsertAsync(Guid.NewGuid());
        var sql = operation switch
        {
            "UPDATE" => $"UPDATE maintenance.\"{table}\" SET {assignment} WHERE \"TerminalId\"=@terminal",
            "DELETE" => $"DELETE FROM maintenance.\"{table}\" WHERE \"TerminalId\"=@terminal",
            // Include the referencing table so FK preflight cannot mask the append-only trigger.
            _ => table == "LocationChangeSets"
                ? """TRUNCATE maintenance."LocationChangeSets",maintenance."LocationRevisions",maintenance."AssetInstallations" """
                : """TRUNCATE maintenance."LocationRevisions" """
        };
        var error = await Assert.ThrowsAsync<PostgresException>(() => store.ExecuteAsync(sql, IsolationLevel.Serializable,
            LocationTestStore.Parameter("terminal", NpgsqlTypes.NpgsqlDbType.Uuid, store.TerminalId)));
        Assert.Equal("42501", error.SqlState);
        Assert.Single(await HistoryTestSupport.RevisionsAsync(store));
    }
}
