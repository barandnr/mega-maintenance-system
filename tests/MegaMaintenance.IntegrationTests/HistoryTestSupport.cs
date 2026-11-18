using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal static class HistoryTestSupport
{
    internal const string Migration = "20261117053448_AddLocationHistory";
    internal const string PreviousMigration = "20261116132335_AddTerminalLocations";

    internal static async Task<string> CreateDatabaseAsync(string validatedConnection)
    {
        var name = "mega_history_" + Guid.NewGuid().ToString("N") + "_tests";
        await using var connection = new NpgsqlConnection(validatedConnection);
        await connection.OpenAsync();
        using var identifiers = new NpgsqlCommandBuilder();
        await using var command = new NpgsqlCommand("CREATE DATABASE " + identifiers.QuoteIdentifier(name), connection);
        await command.ExecuteNonQueryAsync();
        // Each isolated DB has its own connection string. Avoid retaining an idle pool per test DB.
        return new NpgsqlConnectionStringBuilder(validatedConnection) { Database = name, Pooling = false }.ConnectionString;
    }

    internal static async Task<LocationRevision[]> RevisionsAsync(LocationTestStore store)
    {
        await using var scope = store.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().LocationRevisions.AsNoTracking()
            .Where(row => row.TerminalId == store.TerminalId).OrderBy(row => row.LocationId).ThenBy(row => row.RevisionNumber).ToArrayAsync();
    }

    internal static async Task<LocationChangeSet[]> GroupsAsync(LocationTestStore store)
    {
        await using var scope = store.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().LocationChangeSets.AsNoTracking()
            .Where(row => row.TerminalId == store.TerminalId).OrderBy(row => row.TreeVersion).ToArrayAsync();
    }

    internal static async Task<TerminalLocationHistoryHead?> HeadAsync(LocationTestStore store)
    {
        await using var scope = store.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().TerminalLocationHistoryHeads.AsNoTracking()
            .SingleOrDefaultAsync(row => row.TerminalId == store.TerminalId);
    }

    internal static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    internal static async Task GrantSyntheticDmlAsync(LocationTestStore store)
    {
        await using var connection = await store.OpenAsync();
        await ExecuteAsync(connection, """
            GRANT USAGE ON SCHEMA maintenance TO mega_history_runtime;
            GRANT SELECT ON maintenance."Locations",maintenance."Terminals" TO mega_history_runtime;
            GRANT INSERT,UPDATE,DELETE,TRUNCATE ON maintenance."Locations" TO mega_history_runtime;
            """);
        // Deliberately synthetic-only: no production runtime DML is enabled by the migration.
    }

    internal sealed record PathRow(Guid Id, Guid[] Ids, long[] Revisions, string[] Names);

    internal static async Task<PathRow[]?> ReadCutAsync(LocationTestStore store, Guid terminal, long version)
    {
        await using var connection = await store.OpenAsync();
        await using var command = new NpgsqlCommand("""
            WITH RECURSIVE cut AS (
                SELECT 1 FROM maintenance."LocationChangeSets" WHERE "TerminalId"=@terminal AND "TreeVersion"=@version
            ), state AS MATERIALIZED (
                SELECT DISTINCT ON (r."LocationId") r."TerminalId",r."LocationId",r."RevisionNumber",r."DisplayName",r."ParentId"
                FROM maintenance."LocationRevisions" r WHERE r."TerminalId"=@terminal AND r."TreeVersion"<=@version
                ORDER BY r."LocationId",r."TreeVersion" DESC,r."RevisionNumber" DESC
            ), tree AS (
                SELECT s."TerminalId",s."LocationId",ARRAY[s."LocationId"] ids,
                    ARRAY[s."RevisionNumber"] revisions,ARRAY[s."DisplayName"] names
                FROM state s WHERE s."ParentId" IS NULL AND EXISTS(SELECT 1 FROM cut)
                UNION ALL
                SELECT c."TerminalId",c."LocationId",p.ids||c."LocationId",p.revisions||c."RevisionNumber",p.names||c."DisplayName"
                FROM state c JOIN tree p ON c."ParentId"=p."LocationId" AND c."TerminalId"=p."TerminalId"
                WHERE c."TerminalId"=@terminal
            ) CYCLE "LocationId" SET is_cycle USING visited
            SELECT "LocationId",ids,revisions,names,is_cycle,(SELECT count(*) FROM state),true FROM tree
            UNION ALL
            SELECT NULL,NULL,NULL,NULL,false,(SELECT count(*) FROM state),EXISTS(SELECT 1 FROM cut) WHERE NOT EXISTS(SELECT 1 FROM tree)
            """, connection);
        command.Parameters.AddWithValue("terminal", terminal);
        command.Parameters.AddWithValue("version", version);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<PathRow>();
        long stateCount = 0;
        while (await reader.ReadAsync())
        {
            if (!reader.GetBoolean(6)) return null; // Unknown/no such committed cut; never invent prior history.
            if (reader.GetBoolean(4)) throw new InvalidOperationException("Cyclic historical cut.");
            stateCount = reader.GetInt64(5);
            if (!reader.IsDBNull(0)) rows.Add(new(reader.GetGuid(0), reader.GetFieldValue<Guid[]>(1),
                reader.GetFieldValue<long[]>(2), reader.GetFieldValue<string[]>(3)));
        }
        if (rows.Count != stateCount) throw new InvalidOperationException("Incomplete historical ancestry.");
        return [.. rows];
    }
}
