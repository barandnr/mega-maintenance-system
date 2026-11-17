using System.Data;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AssetInstallationSecurityTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("SELECT * FROM maintenance.\"AssetInstallations\"")]
    [InlineData("INSERT INTO maintenance.\"AssetInstallations\" DEFAULT VALUES")]
    [InlineData("UPDATE maintenance.\"AssetInstallations\" SET \"ClosedRecordedAtUtc\"=clock_timestamp() WHERE false")]
    [InlineData("DELETE FROM maintenance.\"AssetInstallations\" WHERE false")]
    [InlineData("TRUNCATE maintenance.\"AssetInstallations\"")]
    [InlineData("SELECT maintenance.asset_installation_open(NULL,NULL,NULL)")]
    [InlineData("SELECT maintenance.asset_installation_close(NULL,NULL)")]
    [InlineData("SELECT maintenance.asset_installation_move(NULL,NULL,NULL)")]
    [InlineData("SELECT maintenance.asset_installation_replace(NULL,NULL,NULL)")]
    [InlineData("SELECT maintenance.asset_installation_position_mark(NULL,true)")]
    [InlineData("SELECT maintenance.asset_installation_insert_guard()")]
    [InlineData("SET ROLE mega_asset_installation_writer")]
    [InlineData("SET ROLE mega_location_history_writer")]
    [InlineData("ALTER TABLE maintenance.\"AssetInstallations\" DISABLE TRIGGER ALL")]
    public async Task RuntimeHasNoInstallationAccessOrPrivilegeEscalation(string sql)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using (var migrator = await store.OpenAsync())
            await HistoryTestSupport.ExecuteAsync(migrator, "GRANT USAGE ON SCHEMA maintenance TO mega_history_runtime");
        await using var runtime = await store.OpenAsync(runtime: true);
        await InstallationTestStore.AssertErrorAsync(runtime, sql, "42501");
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData("INSERT INTO maintenance.\"AssetInstallations\" DEFAULT VALUES")]
    [InlineData("INSERT INTO maintenance.\"AssetInstallations\"(\"Id\") SELECT gen_random_uuid() WHERE false")]
    [InlineData("UPDATE maintenance.\"AssetInstallations\" SET \"ClosedRecordedAtUtc\"=clock_timestamp() WHERE false")]
    [InlineData("DELETE FROM maintenance.\"AssetInstallations\" WHERE false")]
    [InlineData("TRUNCATE maintenance.\"AssetInstallations\"")]
    public async Task DdlOwnersOrdinaryAdHocMutationsIncludingEmptyStatementsAreRejected(string sql)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET app.installation_writer='mega_asset_installation_writer'");
        await InstallationTestStore.AssertErrorAsync(connection, sql, "42501");
    }

    [Theory]
    [InlineData("Id", "gen_random_uuid()")]
    [InlineData("AssetId", "gen_random_uuid()")]
    [InlineData("TerminalId", "gen_random_uuid()")]
    [InlineData("LocationId", "gen_random_uuid()")]
    [InlineData("FunctionalPositionId", "gen_random_uuid()")]
    [InlineData("PositionRevisionNumber", "2")]
    [InlineData("OpenedTreeVersion", "2")]
    [InlineData("InstallationNumber", "2")]
    [InlineData("OpenedRecordedAtUtc", "clock_timestamp()")]
    [InlineData("InstalledEffectiveAtUtc", "clock_timestamp()")]
    [InlineData("RemovedEffectiveAtUtc", "clock_timestamp()")]
    public async Task RowGuardPreservesEveryOpeningFieldEvenWithSyntheticBroadUpdateGrant(string column, string value)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var id = await store.InstallAsync();
        await using var connection = await store.OpenAsync();
        // Explicit fault injection in this isolated database tests the row guard independently of column ACL.
        await HistoryTestSupport.ExecuteAsync(connection, "GRANT UPDATE ON maintenance.\"AssetInstallations\" TO mega_asset_installation_writer; SET ROLE mega_asset_installation_writer");
        await InstallationTestStore.AssertErrorAsync(connection,
            $"""UPDATE maintenance."AssetInstallations" SET "{column}"={value},"ClosedRecordedAtUtc"=clock_timestamp() WHERE "Id"='{id}'""", "23514");
        Assert.Null(Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);
    }

    [Fact]
    public async Task ClosedRowsCannotReopenOrChangeClosureAndWriterCannotRemoveEmptyHistory()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SET ROLE mega_asset_installation_writer");
        await InstallationTestStore.AssertErrorAsync(connection, "DELETE FROM maintenance.\"AssetInstallations\" WHERE false", "42501");
        await InstallationTestStore.AssertErrorAsync(connection, "TRUNCATE maintenance.\"AssetInstallations\"", "42501");
        await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE");
        var id = await store.InstallAsync();
        await using var close = InstallationTestStore.CloseCommand(connection, store.AssetId, id);
        await close.ExecuteNonQueryAsync();
        var before = Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc;
        await HistoryTestSupport.ExecuteAsync(connection, "SET ROLE mega_asset_installation_writer");
        await InstallationTestStore.AssertErrorAsync(connection, $"""UPDATE maintenance."AssetInstallations" SET "ClosedRecordedAtUtc"=NULL WHERE "Id"='{id}'""", "23514");
        await InstallationTestStore.AssertErrorAsync(connection, $"""UPDATE maintenance."AssetInstallations" SET "ClosedRecordedAtUtc"=clock_timestamp() WHERE "Id"='{id}'""", "23514");
        Assert.Equal(before, Assert.Single(await store.ReadAsync()).ClosedRecordedAtUtc);
    }

    [Fact]
    public async Task CatalogProvesNarrowRolesFunctionsAndPartialGlobalAssetUniqueness()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*),bool_and(p.provolatile='v' AND p.proconfig=ARRAY['search_path=pg_catalog, pg_temp'])
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='maintenance' AND p.proname LIKE 'asset_installation_%'
            """, connection);
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync());
            Assert.Equal(9L, reader.GetInt64(0));
            Assert.True(reader.GetBoolean(1));
        }
        command.CommandText = """
            SELECT NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolinherit
                AND NOT rolreplication AND NOT rolbypassrls FROM pg_roles WHERE rolname='mega_asset_installation_writer'
            """;
        Assert.Equal(true, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT (SELECT relowner=current_user::regrole FROM pg_class WHERE oid='maintenance."AssetInstallations"'::regclass)
                AND (SELECT nspowner<>'mega_asset_installation_writer'::regrole FROM pg_namespace WHERE nspname='maintenance')
                AND (SELECT bool_and(CASE
                    WHEN p.proname IN('asset_installation_open','asset_installation_close','asset_installation_move','asset_installation_replace')
                        THEN p.prosecdef AND p.proowner='mega_asset_installation_writer'::regrole
                    WHEN p.proname='asset_installation_insert_guard' THEN p.prosecdef AND p.proowner=current_user::regrole
                    ELSE NOT p.prosecdef AND p.proowner=current_user::regrole END)
                    FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    WHERE n.nspname='maintenance' AND p.proname LIKE 'asset_installation_%')
            """;
        Assert.Equal(true, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT bool_and(NOT has_any_column_privilege('mega_asset_installation_writer',c.oid,'INSERT,UPDATE,REFERENCES')
                AND NOT has_table_privilege('mega_asset_installation_writer',c.oid,'DELETE,TRUNCATE,TRIGGER'))
            FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='maintenance' AND c.relname<>'AssetInstallations'
            """;
        Assert.Equal(true, await command.ExecuteScalarAsync());
        command.CommandText = """
            SELECT indexdef FROM pg_indexes WHERE schemaname='maintenance' AND indexname='UX_AssetInstallations_OneOpenPerAsset'
            """;
        var definition = Assert.IsType<string>(await command.ExecuteScalarAsync());
        Assert.Contains("(\"AssetId\") WHERE (\"ClosedRecordedAtUtc\" IS NULL)", definition, StringComparison.Ordinal);
        Assert.DoesNotContain("TerminalId", definition, StringComparison.Ordinal);
        command.CommandText = """
            SELECT count(*),bool_and(confdeltype='r') FROM pg_constraint WHERE conrelid='maintenance."AssetInstallations"'::regclass AND contype='f'
            """;
        await using var foreignKeys = await command.ExecuteReaderAsync();
        Assert.True(await foreignKeys.ReadAsync());
        Assert.Equal(4L, foreignKeys.GetInt64(0));
        Assert.True(foreignKeys.GetBoolean(1));
    }

    [Theory]
    [InlineData("FunctionalPositionId", "NULL", "PositionRevisionNumber", "1")]
    [InlineData("FunctionalPositionId", "gen_random_uuid()", "PositionRevisionNumber", "NULL")]
    [InlineData("InstalledEffectiveAtUtc", "clock_timestamp()", "RemovedEffectiveAtUtc", "NULL")]
    [InlineData("InstalledEffectiveAtUtc", "NULL", "RemovedEffectiveAtUtc", "clock_timestamp()")]
    [InlineData("InstallationNumber", "0", "OpenedTreeVersion", "1")]
    [InlineData("OpenedRecordedAtUtc", "'infinity'::timestamptz", "OpenedTreeVersion", "1")]
    [InlineData("OpenedRecordedAtUtc", "'2026-01-02T00:00:00Z'::timestamptz", "ClosedRecordedAtUtc", "'2026-01-01T00:00:00Z'::timestamptz")]
    public async Task ChecksRejectNullPairAndUnknownEffectiveTimeEvenWithoutDerivationTrigger(string first, string firstValue, string second, string secondValue)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // DDL fault injection isolates CHECK semantics. All changes roll back, including trigger state.
        await HistoryTestSupport.ExecuteAsync(connection, "ALTER TABLE maintenance.\"AssetInstallations\" DISABLE TRIGGER asset_installations_insert; SET LOCAL ROLE mega_asset_installation_writer");
        var columns = new Dictionary<string, string>
        {
            ["Id"] = "gen_random_uuid()",
            ["AssetId"] = $"'{store.AssetId}'",
            ["TerminalId"] = $"'{store.TerminalId}'",
            ["LocationId"] = $"'{store.LocationId}'",
            ["InstallationNumber"] = "1",
            ["OpenedTreeVersion"] = "1",
            ["OpenedRecordedAtUtc"] = "clock_timestamp()",
            [first] = firstValue,
            [second] = secondValue
        };
        var sql = "INSERT INTO maintenance.\"AssetInstallations\"(" + string.Join(',', columns.Keys.Select(key => '"' + key + '"'))
            + ") VALUES(" + string.Join(',', columns.Values) + ")";
        await InstallationTestStore.AssertErrorAsync(connection, sql, "23514");
        await transaction.RollbackAsync();
        Assert.Empty(await store.ReadAsync());
    }

    [Theory]
    [InlineData("asset")]
    [InlineData("location")]
    [InlineData("tree")]
    [InlineData("position")]
    public async Task CompositeForeignKeysRejectInvalidReferencesIndependentlyOfInsertTrigger(string reference)
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var position = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection,
            "ALTER TABLE maintenance.\"AssetInstallations\" DISABLE TRIGGER asset_installations_insert; SET LOCAL ROLE mega_asset_installation_writer");
        var asset = reference == "asset" ? Guid.NewGuid() : store.AssetId;
        var location = reference == "location" ? store.OtherLocationId : store.LocationId;
        var tree = reference == "tree" ? 999 : 1;
        var revision = reference == "position" ? 999 : 1;
        await InstallationTestStore.AssertErrorAsync(connection, $"""
            INSERT INTO maintenance."AssetInstallations"("Id","AssetId","TerminalId","LocationId",
                "FunctionalPositionId","PositionRevisionNumber","OpenedTreeVersion","InstallationNumber","OpenedRecordedAtUtc")
            VALUES(gen_random_uuid(),'{asset}','{store.TerminalId}','{location}','{position}',{revision},{tree},1,clock_timestamp())
            """, "23503");
        await transaction.RollbackAsync();
        Assert.Empty(await store.ReadAsync());
    }

    [Fact]
    public async Task DefinerTriggerUsesQualifiedTablesDespiteTempTablesAndSearchPath()
    {
        await using var store = await InstallationTestStore.CreateAsync(database.ConnectionString, isolated: true);
        var position = await store.Positions.InsertAsync();
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, """
            CREATE TEMP TABLE "TerminalLocationHistoryHeads"("TerminalId" uuid,"LastTreeVersion" bigint);
            CREATE TEMP TABLE "FunctionalPositionRevisions"("TerminalId" uuid,"PositionId" uuid,"RevisionNumber" bigint);
            SET search_path=pg_temp,public;
            SET app.actor_id='synthetic-forged-actor';
            """);
        await using var open = store.OpenCommand(connection, position: position);
        await open.ExecuteScalarAsync();
        var row = Assert.Single(await store.ReadAsync());
        Assert.Equal(1, row.OpenedTreeVersion);
        Assert.Equal(1, row.PositionRevisionNumber);
    }
}
