using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddLocationHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(HistoryPreflight);
        migrationBuilder.CreateTable(
            name: "TerminalLocationHistoryHeads",
            schema: "maintenance",
            columns: table => new
            {
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                LastTreeVersion = table.Column<long>(type: "bigint", nullable: false),
                RecordingGenerationId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TerminalLocationHistoryHeads", x => x.TerminalId);
                table.CheckConstraint("CK_HistoryHeads_Generation", "\"RecordingGenerationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_HistoryHeads_Version", "\"LastTreeVersion\" >= 0");
                table.ForeignKey(
                    name: "FK_TerminalLocationHistoryHeads_Terminals_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LocationChangeSets",
            schema: "maintenance",
            columns: table => new
            {
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                TreeVersion = table.Column<long>(type: "bigint", nullable: false),
                RecordingGenerationId = table.Column<Guid>(type: "uuid", nullable: false),
                DatabaseTransactionId = table.Column<ulong>(type: "xid8", nullable: false),
                FirstRecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                OriginKind = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationChangeSets", x => new { x.TerminalId, x.TreeVersion });
                table.CheckConstraint("CK_ChangeSets_Generation", "\"RecordingGenerationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_ChangeSets_Origin", "\"OriginKind\" IN (1, 2)");
                table.CheckConstraint("CK_ChangeSets_Version", "\"TreeVersion\" > 0");
                table.ForeignKey(
                    name: "FK_LocationChangeSets_TerminalLocationHistoryHeads_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "TerminalLocationHistoryHeads",
                    principalColumn: "TerminalId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "LocationRevisions",
            schema: "maintenance",
            columns: table => new
            {
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                RevisionNumber = table.Column<long>(type: "bigint", nullable: false),
                PreviousRevisionNumber = table.Column<long>(type: "bigint", nullable: true),
                TreeVersion = table.Column<long>(type: "bigint", nullable: false),
                CaptureOrdinal = table.Column<long>(type: "bigint", nullable: false),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ChangeKind = table.Column<short>(type: "smallint", nullable: false),
                ActorUserId = table.Column<Guid>(type: "uuid", nullable: true),
                EffectiveAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LocationRevisions", x => new { x.TerminalId, x.LocationId, x.RevisionNumber });
                table.CheckConstraint("CK_Revisions_Capture", "\"CaptureOrdinal\" > 0");
                table.CheckConstraint("CK_Revisions_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_Revisions_Kind", "(\"RevisionNumber\" = 1 AND \"ChangeKind\" IN (1,2)) OR (\"RevisionNumber\" > 1 AND \"ChangeKind\" IN (3,4,5))");
                table.CheckConstraint("CK_Revisions_Parent", "\"ParentId\" IS NULL OR (\"ParentId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ParentId\" <> \"LocationId\")");
                table.CheckConstraint("CK_Revisions_Sequence", "(\"RevisionNumber\" = 1 AND \"PreviousRevisionNumber\" IS NULL) OR (\"RevisionNumber\" > 1 AND \"PreviousRevisionNumber\" = \"RevisionNumber\" - 1 AND \"PreviousRevisionNumber\" IS NOT NULL)");
                table.CheckConstraint("CK_Revisions_UnknownActor", "\"ActorUserId\" IS NULL");
                table.CheckConstraint("CK_Revisions_UnknownEffectiveTime", "\"EffectiveAtUtc\" IS NULL");
                table.ForeignKey(
                    name: "FK_LocationRevisions_LocationChangeSets_TerminalId_TreeVersion",
                    columns: x => new { x.TerminalId, x.TreeVersion },
                    principalSchema: "maintenance",
                    principalTable: "LocationChangeSets",
                    principalColumns: ChangeSetColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LocationRevisions_LocationRevisions_TerminalId_LocationId_P~",
                    columns: x => new { x.TerminalId, x.LocationId, x.PreviousRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "LocationRevisions",
                    principalColumns: RevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LocationRevisions_Locations_TerminalId_LocationId",
                    columns: x => new { x.TerminalId, x.LocationId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: LocationColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_LocationRevisions_Locations_TerminalId_ParentId",
                    columns: x => new { x.TerminalId, x.ParentId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: LocationColumns,
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_LocationChangeSets_TerminalId_RecordingGenerationId_Databas~",
            schema: "maintenance",
            table: "LocationChangeSets",
            columns: TransactionColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_LocationRevisions_TerminalId_LocationId_PreviousRevisionNum~",
            schema: "maintenance",
            table: "LocationRevisions",
            columns: PreviousColumns);

        migrationBuilder.CreateIndex(
            name: "IX_LocationRevisions_TerminalId_LocationId_TreeVersion_Revisio~",
            schema: "maintenance",
            table: "LocationRevisions",
            columns: TimelineColumns,
            descending: TimelineDescending);

        migrationBuilder.CreateIndex(
            name: "IX_LocationRevisions_TerminalId_ParentId",
            schema: "maintenance",
            table: "LocationRevisions",
            columns: ParentColumns);

        migrationBuilder.CreateIndex(
            name: "IX_LocationRevisions_TerminalId_TreeVersion_CaptureOrdinal_Loc~",
            schema: "maintenance",
            table: "LocationRevisions",
            columns: CaptureColumns);
        migrationBuilder.Sql(HistoryCapture);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("History rollback requires explicit approval and a data-preserving plan.");
    }
}
