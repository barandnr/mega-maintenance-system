using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PhysicalAssetSecurityTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StatementGuardsRejectAllMutationIncludingEmptyTablesNoOpAndZeroRows(bool populated)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        var id = Guid.NewGuid();
        if (populated)
        {
            await using var insert = AssetTestStore.InsertCommand(connection, id);
            await insert.ExecuteNonQueryAsync();
        }
        foreach (var sql in new[]
        {
            """UPDATE maintenance."PhysicalAssets" SET "DisplayName"='changed'""",
            """UPDATE maintenance."PhysicalAssets" SET "Manufacturer"='changed',"Model"='changed',"SerialNumber"='changed',"SerialNumberPresence"=1""",
            """UPDATE maintenance."PhysicalAssets" SET "Id"=gen_random_uuid(),"CreatedAtUtc"=CURRENT_TIMESTAMP""",
            """UPDATE maintenance."PhysicalAssets" SET "DisplayName"="DisplayName" """,
            """UPDATE maintenance."PhysicalAssets" SET "DisplayName"='changed' WHERE false""",
            """DELETE FROM maintenance."PhysicalAssets" """,
            """DELETE FROM maintenance."PhysicalAssets" WHERE false""",
            """TRUNCATE maintenance."PhysicalAssets",maintenance."AssetInstallations" """
        })
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.True(error.SqlState == "42501", sql + ": " + error.MessageText);
        }
        await using var verify = new NpgsqlCommand("""SELECT "Id","DisplayName","Manufacturer","Model","SerialNumber","SerialNumberPresence","CreatedAtUtc" FROM maintenance."PhysicalAssets" """, connection);
        await using var reader = await verify.ExecuteReaderAsync();
        Assert.Equal(populated, await reader.ReadAsync());
        if (populated)
        {
            Assert.Equal(id, reader.GetGuid(0));
            Assert.Equal(" Sentetik İıŞş 日本語 🔧 ", reader.GetString(1));
            for (var i = 2; i <= 4; i++) Assert.True(reader.IsDBNull(i));
            Assert.Equal(0, reader.GetInt16(5));
            Assert.Equal(new DateTime(2026, 11, 17, 9, 0, 0, DateTimeKind.Utc).AddTicks(123450), reader.GetDateTime(6));
            Assert.False(await reader.ReadAsync());
        }
    }

    [Theory]
    [InlineData("INSERT INTO maintenance.\"PhysicalAssets\"(\"Id\",\"DisplayName\",\"SerialNumberPresence\",\"CreatedAtUtc\") VALUES(gen_random_uuid(),'forged',0,CURRENT_TIMESTAMP)")]
    [InlineData("SELECT * FROM maintenance.\"PhysicalAssets\"")]
    [InlineData("UPDATE maintenance.\"PhysicalAssets\" SET \"DisplayName\"='forged'")]
    [InlineData("DELETE FROM maintenance.\"PhysicalAssets\"")]
    [InlineData("TRUNCATE maintenance.\"PhysicalAssets\"")]
    [InlineData("ALTER TABLE maintenance.\"PhysicalAssets\" DISABLE TRIGGER physical_assets_immutable")]
    [InlineData("DROP TRIGGER physical_assets_immutable ON maintenance.\"PhysicalAssets\"")]
    [InlineData("SELECT maintenance.physical_assets_reject_mutation()")]
    [InlineData("SET ROLE mega_tests")]
    [InlineData("SET ROLE mega_location_history_writer")]
    [InlineData("SET session_replication_role=replica")]
    public async Task ActualRuntimeCannotAccessAssetsOrDisableProtection(string sql)
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using (var owner = await store.OpenAsync())
            await HistoryTestSupport.ExecuteAsync(owner, "GRANT USAGE ON SCHEMA maintenance TO mega_history_runtime");
        await using var runtime = await store.OpenAsync(runtime: true);
        await using var command = new NpgsqlCommand(sql, runtime);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync())).SqlState);
    }

    [Fact]
    public async Task CatalogProvesSeparateOwnersClosedAclsAndUnchangedHistoryPrivileges()
    {
        await using var store = await AssetTestStore.CreateAsync(database.ConnectionString, isolated: true);
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT current_user='mega_tests',
                NOT (SELECT rolsuper OR rolcreaterole FROM pg_roles WHERE rolname=current_user),
                NOT pg_has_role('mega_history_runtime',current_user,'MEMBER'),
                NOT has_schema_privilege('mega_history_runtime','maintenance','CREATE'),
                NOT has_table_privilege('mega_history_runtime','maintenance."PhysicalAssets"','SELECT,INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER'),
                NOT has_function_privilege('mega_history_runtime','maintenance.physical_assets_reject_mutation()','EXECUTE'),
                NOT has_table_privilege('mega_history_runtime','maintenance."LocationRevisions"','INSERT,UPDATE,DELETE,TRUNCATE'),
                NOT pg_has_role('mega_history_runtime','mega_location_history_writer','MEMBER'),
                (SELECT relowner=(SELECT oid FROM pg_roles WHERE rolname=current_user) FROM pg_class WHERE oid='maintenance."PhysicalAssets"'::regclass),
                (SELECT pg_get_userbyid(nspowner)<> 'mega_history_runtime' FROM pg_namespace WHERE nspname='maintenance'),
                (SELECT NOT prosecdef AND proconfig=ARRAY['search_path=pg_catalog, pg_temp'] FROM pg_proc WHERE oid='maintenance.physical_assets_reject_mutation()'::regprocedure),
                (SELECT count(*)=1 FROM pg_indexes WHERE schemaname='maintenance' AND tablename='PhysicalAssets'),
                (SELECT count(*)=0 FROM pg_class c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) a
                 WHERE c.oid='maintenance."PhysicalAssets"'::regclass AND a.grantee<>c.relowner)
            """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        for (var i = 0; i < reader.FieldCount; i++) Assert.True(reader.GetBoolean(i), "Asset privilege check " + i);
    }
}
