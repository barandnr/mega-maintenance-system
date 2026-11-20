using MegaMaintenance.Application.Authorization;

namespace MegaMaintenance.Infrastructure.Authorization;

// Every substituted fragment below comes from a closed enum/bool switch. All locator, search,
// evidence and keyset values are Npgsql parameters. No caller supplies SQL or an IQueryable.
internal static class ScopedInventorySql
{
    private const string Paths = """
        admitted_paths AS (
            SELECT p."TerminalId",p."AssetId"
            FROM jsonb_to_recordset(@paths) AS p("TerminalId" uuid,"AssetId" uuid)
        )
        """;

    internal static string Parent => "WITH " + Paths + """

        SELECT EXISTS(SELECT 1 FROM maintenance."Terminals" t WHERE t."Id"=@parent
            AND EXISTS(SELECT 1 FROM admitted_paths p WHERE p."TerminalId"=t."Id")) AS "Value"
        """;

    internal static string Rows(bool historical) => $$"""
        -- C1-B.3 rows: shared SQL-authorized set; never a live authority-reader implementation.
        WITH RECURSIVE {{Paths}},
        installations AS (
            SELECT i."Id" AS "InstallationId",i."AssetId",i."TerminalId",i."LocationId",
                i."FunctionalPositionId",i."PositionRevisionNumber",i."OpenedTreeVersion",
                count(*) OVER(PARTITION BY i."AssetId") AS "InstallationCount"
            FROM maintenance."AssetInstallations" i
            WHERE (@as_of IS NULL AND i."ClosedRecordedAtUtc" IS NULL)
                OR (@as_of IS NOT NULL AND i."OpenedRecordedAtUtc"<=@as_of
                    AND (i."ClosedRecordedAtUtc" IS NULL OR @as_of<i."ClosedRecordedAtUtc"))
        ),
        scoped AS (
            SELECT a."Id" AS "AssetId",a."DisplayName",i."InstallationId",i."TerminalId",i."LocationId",
                i."FunctionalPositionId",i."PositionRevisionNumber",i."OpenedTreeVersion",i."InstallationCount"
            FROM maintenance."PhysicalAssets" a JOIN installations i ON i."AssetId"=a."Id"
            WHERE EXISTS(SELECT 1 FROM admitted_paths p WHERE p."TerminalId"=i."TerminalId"
                AND (p."AssetId" IS NULL OR p."AssetId"=a."Id"))
                AND (@parent IS NULL OR i."TerminalId"=@parent)
                AND (@terminal IS NULL OR i."TerminalId"=@terminal)
                AND (@asset IS NULL OR a."Id"=@asset)
                AND (@location IS NULL OR i."LocationId"=@location)
                AND (@position IS NULL OR i."FunctionalPositionId"=@position)
                AND (@search IS NULL OR strpos(a."DisplayName",@search)>0)
        ),
        walk AS (
            SELECT b."AssetId",b."TerminalId",b."OpenedTreeVersion",n."NodeId",n."ParentId",n."DisplayName",n."NodeValid",
                0 AS depth,ARRAY[n."NodeId"] AS visited
            FROM scoped b JOIN LATERAL ({{Node(historical, false)}}) n ON true
            UNION ALL
            SELECT w."AssetId",w."TerminalId",w."OpenedTreeVersion",n."NodeId",n."ParentId",n."DisplayName",n."NodeValid",
                w.depth+1,w.visited||n."NodeId"
            FROM walk w JOIN LATERAL ({{Node(historical, true)}}) n ON true
            WHERE w."ParentId" IS NOT NULL AND NOT (w."ParentId"=ANY(w.visited))
        ),
        location_paths AS (
            SELECT w."AssetId",array_agg(w."NodeId" ORDER BY w.depth DESC) AS "LocationIds",
                array_agg(w."DisplayName" ORDER BY w.depth DESC) AS "LocationNames",
                (bool_or(w."ParentId" IS NULL) AND bool_and(w."NodeValid")) AS "IsComplete"
            FROM walk w GROUP BY w."AssetId"
        ),
        enriched AS (
            SELECT b."AssetId",b."DisplayName",b."InstallationId",b."LocationId",p."LocationIds",p."LocationNames",
                pos."DisplayName" AS "PositionDisplayName",pos."TagNumber" AS "PositionTagNumber",
                (b."InstallationCount"=1 AND p."IsComplete" AND EXISTS(
                    SELECT 1 FROM maintenance."LocationChangeSets" cut JOIN maintenance."TerminalLocationHistoryHeads" head
                    ON head."TerminalId"=cut."TerminalId" AND head."RecordingGenerationId"=cut."RecordingGenerationId"
                    WHERE cut."TerminalId"=b."TerminalId" AND cut."TreeVersion"=b."OpenedTreeVersion"
                        AND 0<cut."TreeVersion" AND cut."TreeVersion"<=head."LastTreeVersion")
                    AND ((b."FunctionalPositionId" IS NULL AND b."PositionRevisionNumber" IS NULL)
                        OR (b."FunctionalPositionId" IS NOT NULL AND b."PositionRevisionNumber">0
                            AND pos."PositionId" IS NOT NULL AND EXISTS(
                                SELECT 1 FROM maintenance."FunctionalPositionRevisions" pin
                                WHERE pin."TerminalId"=b."TerminalId" AND pin."PositionId"=b."FunctionalPositionId"
                                    AND pin."RevisionNumber"=b."PositionRevisionNumber")))) AS "IsValid"
            FROM scoped b LEFT JOIN location_paths p ON p."AssetId"=b."AssetId"
            LEFT JOIN LATERAL (
                SELECT r."PositionId",r."DisplayName",r."TagNumber"
                FROM maintenance."FunctionalPositionRevisions" r JOIN maintenance."FunctionalPositions" h
                    ON h."TerminalId"=r."TerminalId" AND h."Id"=r."PositionId"
                WHERE r."TerminalId"=b."TerminalId" AND r."PositionId"=b."FunctionalPositionId"
                    {{(historical ? "AND r.\"RevisionNumber\"=b.\"PositionRevisionNumber\"" : "")}}
                ORDER BY r."RevisionNumber" DESC LIMIT 1
            ) pos ON true
        )
        """;

    internal static string Integrity(bool historical) => Rows(historical) + """

        SELECT EXISTS(SELECT 1 FROM enriched e WHERE e."IsValid" IS NOT TRUE) AS "Value"
        """;
    internal static string Count(bool historical) => Rows(historical) + """

        SELECT count(*) AS "Value" FROM enriched e WHERE e."IsValid"
        """;

    internal static string Projection(bool historical, InventorySort sort) => Rows(historical) + $$"""

        -- C1-B.3 projection: only approved customer fields, no entity or future event metadata.
        SELECT {{(historical ? "e.\"InstallationId\"," : "")}}e."AssetId",e."DisplayName",e."LocationId",
            e."LocationIds",e."LocationNames",e."PositionDisplayName",e."PositionTagNumber"
        FROM enriched e WHERE e."IsValid" AND (@after_asset IS NULL OR {{After(sort)}})
        ORDER BY {{Order(sort)}} LIMIT @take
        """;

    internal static string Distinct(bool historical, InventoryDistinctField field) => Rows(historical) + $$"""

        SELECT d."Value" FROM (
            SELECT DISTINCT {{Dimension(field)}} AS "Value" FROM enriched e WHERE e."IsValid"
        ) d ORDER BY d."Value" COLLATE "C" NULLS LAST
        """;

    private static string Node(bool historical, bool parent)
    {
        var row = parent ? "w" : "b";
        var id = parent ? "\"ParentId\"" : "\"LocationId\"";
        if (!historical) return $$"""
            SELECT l."Id" AS "NodeId",l."ParentId",l."DisplayName",true AS "NodeValid" FROM maintenance."Locations" l
            WHERE l."TerminalId"={{row}}."TerminalId" AND l."Id"={{row}}.{{id}}
            """;
        return $$"""
            SELECT r."LocationId" AS "NodeId",r."ParentId",r."DisplayName",
                (r."RevisionNumber">0 AND EXISTS(SELECT 1 FROM maintenance."Locations" h
                    WHERE h."TerminalId"=r."TerminalId" AND h."Id"=r."LocationId")
                    AND EXISTS(SELECT 1 FROM maintenance."LocationChangeSets" cut
                        JOIN maintenance."TerminalLocationHistoryHeads" head ON head."TerminalId"=cut."TerminalId"
                            AND head."RecordingGenerationId"=cut."RecordingGenerationId" AND cut."TreeVersion"<=head."LastTreeVersion"
                        WHERE cut."TerminalId"=r."TerminalId" AND cut."TreeVersion"=r."TreeVersion")) AS "NodeValid"
            FROM (SELECT r."TerminalId",r."LocationId",r."ParentId",r."DisplayName",r."TreeVersion",r."RevisionNumber"
                FROM maintenance."LocationRevisions" r
                WHERE r."TerminalId"={{row}}."TerminalId" AND r."LocationId"={{row}}.{{id}}
                    AND r."TreeVersion"<={{row}}."OpenedTreeVersion"
                ORDER BY r."TreeVersion" DESC,r."RevisionNumber" DESC LIMIT 1) r
            """;
    }

    private static string Order(InventorySort sort) => sort switch
    {
        InventorySort.AssetIdAscending => "e.\"AssetId\" ASC",
        InventorySort.AssetIdDescending => "e.\"AssetId\" DESC",
        InventorySort.DisplayNameAscending => "e.\"DisplayName\" COLLATE \"C\" ASC,e.\"AssetId\" ASC",
        InventorySort.DisplayNameDescending => "e.\"DisplayName\" COLLATE \"C\" DESC,e.\"AssetId\" DESC",
        _ => throw new ArgumentOutOfRangeException(nameof(sort))
    };
    private static string After(InventorySort sort) => sort switch
    {
        InventorySort.AssetIdAscending => "e.\"AssetId\">@after_asset",
        InventorySort.AssetIdDescending => "e.\"AssetId\"<@after_asset",
        InventorySort.DisplayNameAscending => "(e.\"DisplayName\" COLLATE \"C\",e.\"AssetId\")>(@after_name COLLATE \"C\",@after_asset)",
        InventorySort.DisplayNameDescending => "(e.\"DisplayName\" COLLATE \"C\",e.\"AssetId\")<(@after_name COLLATE \"C\",@after_asset)",
        _ => throw new ArgumentOutOfRangeException(nameof(sort))
    };
    private static string Dimension(InventoryDistinctField field) => field switch
    {
        InventoryDistinctField.AssetDisplayName => "e.\"DisplayName\"",
        InventoryDistinctField.LocationDisplayName => "e.\"LocationNames\"[array_length(e.\"LocationNames\",1)]",
        InventoryDistinctField.PositionDisplayName => "e.\"PositionDisplayName\"",
        InventoryDistinctField.PositionTagNumber => "e.\"PositionTagNumber\"",
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };
}
