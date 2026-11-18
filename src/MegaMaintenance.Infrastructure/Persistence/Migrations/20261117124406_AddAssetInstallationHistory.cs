using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAssetInstallationHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(InstallationPreflight);
        migrationBuilder.CreateTable(
            name: "AssetInstallations",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AssetId = table.Column<Guid>(type: "uuid", nullable: false),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                FunctionalPositionId = table.Column<Guid>(type: "uuid", nullable: true),
                PositionRevisionNumber = table.Column<long>(type: "bigint", nullable: true),
                OpenedTreeVersion = table.Column<long>(type: "bigint", nullable: false),
                InstallationNumber = table.Column<long>(type: "bigint", nullable: false),
                OpenedRecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ClosedRecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                InstalledEffectiveAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RemovedEffectiveAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AssetInstallations", x => x.Id);
                table.CheckConstraint("CK_AssetInstallations_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_AssetInstallations_Number", "\"InstallationNumber\" > 0");
                table.CheckConstraint("CK_AssetInstallations_Position", "(\"FunctionalPositionId\" IS NULL AND \"PositionRevisionNumber\" IS NULL) OR (\"FunctionalPositionId\" IS NOT NULL AND \"PositionRevisionNumber\" IS NOT NULL AND \"PositionRevisionNumber\" > 0)");
                table.CheckConstraint("CK_AssetInstallations_RecordingTime", "isfinite(\"OpenedRecordedAtUtc\") AND (\"ClosedRecordedAtUtc\" IS NULL OR (isfinite(\"ClosedRecordedAtUtc\") AND \"ClosedRecordedAtUtc\" >= \"OpenedRecordedAtUtc\"))");
                table.CheckConstraint("CK_AssetInstallations_UnknownEffectiveTime", "\"InstalledEffectiveAtUtc\" IS NULL AND \"RemovedEffectiveAtUtc\" IS NULL");
                table.ForeignKey(
                    name: "FK_AssetInstallations_FunctionalPositionRevisions_TerminalId_F~",
                    columns: x => new { x.TerminalId, x.FunctionalPositionId, x.PositionRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositionRevisions",
                    principalColumns: PositionRevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssetInstallations_LocationChangeSets_TerminalId_OpenedTree~",
                    columns: x => new { x.TerminalId, x.OpenedTreeVersion },
                    principalSchema: "maintenance",
                    principalTable: "LocationChangeSets",
                    principalColumns: TreeColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssetInstallations_Locations_TerminalId_LocationId",
                    columns: x => new { x.TerminalId, x.LocationId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: LocationColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AssetInstallations_PhysicalAssets_AssetId",
                    column: x => x.AssetId,
                    principalSchema: "maintenance",
                    principalTable: "PhysicalAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AssetInstallations_AssetId_InstallationNumber",
            schema: "maintenance",
            table: "AssetInstallations",
            columns: AssetNumberColumns,
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_AssetInstallations_TerminalId_FunctionalPositionId_Position~",
            schema: "maintenance",
            table: "AssetInstallations",
            columns: InstallationPositionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AssetInstallations_TerminalId_LocationId",
            schema: "maintenance",
            table: "AssetInstallations",
            columns: InstallationLocationColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AssetInstallations_TerminalId_OpenedTreeVersion",
            schema: "maintenance",
            table: "AssetInstallations",
            columns: InstallationTreeColumns);

        migrationBuilder.CreateIndex(
            name: "UX_AssetInstallations_OneOpenPerAsset",
            schema: "maintenance",
            table: "AssetInstallations",
            column: "AssetId",
            unique: true,
            filter: "\"ClosedRecordedAtUtc\" IS NULL");
        migrationBuilder.Sql(InstallationProtocol);
        migrationBuilder.Sql(InstallationCommands);
        migrationBuilder.Sql(InstallationPrivileges);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Installation history requires a separately approved data-preserving rollback plan.");
    }
}
