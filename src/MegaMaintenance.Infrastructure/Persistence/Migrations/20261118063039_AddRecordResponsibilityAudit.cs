using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddRecordResponsibilityAudit : Migration
{
    private static readonly string[] PositionRevisionColumns = ["TerminalId", "PositionId", "RevisionNumber"];
    private static readonly string[] LocationRevisionColumns = ["TerminalId", "LocationId", "RevisionNumber"];
    private static readonly string[] ScopedIdColumns = ["TerminalId", "Id"];
    private static readonly string[] TargetLocationRevisionColumns = ["TargetTerminalId", "TargetLocationId", "TargetRevisionNumber"];
    private static readonly string[] TargetPositionRevisionColumns = ["TargetTerminalId", "TargetPositionId", "TargetRevisionNumber"];
    private static readonly string[] TargetIdentityColumns = ["TargetKind", "TargetOrganizationId", "TargetTerminalId", "TargetLocationId", "TargetPositionId", "TargetAssetId", "TargetInstallationId", "TargetRevisionNumber"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(RecordAuditPreflight);
        migrationBuilder.CreateTable(
            name: "AuditEvents",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                EventKind = table.Column<int>(type: "integer", nullable: false),
                ActorKind = table.Column<int>(type: "integer", nullable: false),
                ActorAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetKind = table.Column<int>(type: "integer", nullable: false),
                TargetOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetTerminalId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetLocationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetPositionId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetInstallationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetRevisionNumber = table.Column<long>(type: "bigint", nullable: true),
                ScopeTerminalId = table.Column<Guid>(type: "uuid", nullable: true),
                ScopeOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                RelatedGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                RelatedResponsibilityId = table.Column<Guid>(type: "uuid", nullable: true),
                ReasonCode = table.Column<int>(type: "integer", nullable: false),
                RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Outcome = table.Column<int>(type: "integer", nullable: false),
                CorrelationId = table.Column<Guid>(type: "uuid", nullable: false),
                DatabaseTransactionId = table.Column<ulong>(type: "xid8", nullable: false),
                ActorValidUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditEvents", x => x.Id);
                table.CheckConstraint("CK_Audit_Actor", "(\"ActorKind\"=1 AND \"ActorAccountId\" IS NULL) OR (\"ActorKind\"=2 AND \"ActorAccountId\" IS NOT NULL)");
                table.CheckConstraint("CK_Audit_ActorContext", "(\"EventKind\"=1 AND \"ActorKind\"=2 AND \"TargetKind\"=0 AND \"ActorValidUntilUtc\" IS NOT NULL AND \"ActorValidUntilUtc\">\"RecordedAtUtc\" AND \"Outcome\"=2 AND \"ReasonCode\"=0 AND \"RelatedResponsibilityId\" IS NULL) OR (\"EventKind\"<>1 AND \"ActorValidUntilUtc\" IS NULL)");
                table.CheckConstraint("CK_Audit_Correlation", "\"CorrelationId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Audit_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Audit_Kind", "\"EventKind\" IN (1,2,3,10,11,12,13,14,15,16,17,18,19,20)");
                table.CheckConstraint("CK_Audit_NoGrant", "\"RelatedGrantId\" IS NULL");
                table.CheckConstraint("CK_Audit_Outcome", "\"Outcome\" BETWEEN 1 AND 4 AND \"ReasonCode\" BETWEEN 0 AND 5");
                table.CheckConstraint("CK_Audit_Target", "(\"TargetKind\"=0 AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=0)\nOR (\"TargetKind\"=1 AND \"TargetOrganizationId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\"=2 AND \"TargetTerminalId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\" IN (3,4) AND \"TargetTerminalId\" IS NOT NULL AND \"TargetLocationId\" IS NOT NULL AND \"TargetOrganizationId\" IS NULL AND \"TargetPositionId\" IS NULL AND \"TargetAssetId\" IS NULL AND \"TargetInstallationId\" IS NULL AND ((\"TargetKind\"=3 AND \"TargetRevisionNumber\" IS NULL) OR (\"TargetKind\"=4 AND \"TargetRevisionNumber\" IS NOT NULL AND \"TargetRevisionNumber\">0)))\nOR (\"TargetKind\" IN (5,6) AND \"TargetTerminalId\" IS NOT NULL AND \"TargetPositionId\" IS NOT NULL AND \"TargetOrganizationId\" IS NULL AND \"TargetLocationId\" IS NULL AND \"TargetAssetId\" IS NULL AND \"TargetInstallationId\" IS NULL AND ((\"TargetKind\"=5 AND \"TargetRevisionNumber\" IS NULL) OR (\"TargetKind\"=6 AND \"TargetRevisionNumber\" IS NOT NULL AND \"TargetRevisionNumber\">0)))\nOR (\"TargetKind\"=7 AND \"TargetAssetId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\"=8 AND \"TargetInstallationId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)");
                table.CheckConstraint("CK_Audit_Time", "isfinite(\"RecordedAtUtc\") AND (\"ActorValidUntilUtc\" IS NULL OR isfinite(\"ActorValidUntilUtc\"))");
                table.ForeignKey(
                    name: "FK_AuditEvents_AssetInstallations_TargetInstallationId",
                    column: x => x.TargetInstallationId,
                    principalSchema: "maintenance",
                    principalTable: "AssetInstallations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_FunctionalPositionRevisions_TargetTerminalId_Ta~",
                    columns: x => new { x.TargetTerminalId, x.TargetPositionId, x.TargetRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositionRevisions",
                    principalColumns: PositionRevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_FunctionalPositions_TargetTerminalId_TargetPosi~",
                    columns: x => new { x.TargetTerminalId, x.TargetPositionId },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositions",
                    principalColumns: ScopedIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_LocationRevisions_TargetTerminalId_TargetLocati~",
                    columns: x => new { x.TargetTerminalId, x.TargetLocationId, x.TargetRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "LocationRevisions",
                    principalColumns: LocationRevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_Locations_TargetTerminalId_TargetLocationId",
                    columns: x => new { x.TargetTerminalId, x.TargetLocationId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: ScopedIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_Organizations_ScopeOrganizationId",
                    column: x => x.ScopeOrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_Organizations_TargetOrganizationId",
                    column: x => x.TargetOrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_PhysicalAssets_TargetAssetId",
                    column: x => x.TargetAssetId,
                    principalSchema: "maintenance",
                    principalTable: "PhysicalAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_Terminals_ScopeTerminalId",
                    column: x => x.ScopeTerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AuditEvents_Terminals_TargetTerminalId",
                    column: x => x.TargetTerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecordResponsibilities",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TargetKind = table.Column<int>(type: "integer", nullable: false),
                TargetOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetTerminalId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetLocationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetPositionId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetAssetId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetInstallationId = table.Column<Guid>(type: "uuid", nullable: true),
                TargetRevisionNumber = table.Column<long>(type: "bigint", nullable: true),
                WorkTerminalId = table.Column<Guid>(type: "uuid", nullable: true),
                WorkOrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                WorkAssociationId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedByAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedRecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                ObservedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                OriginKind = table.Column<int>(type: "integer", nullable: false),
                CreationAuditEventId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecordResponsibilities", x => x.Id);
                table.CheckConstraint("CK_Responsibilities_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Responsibilities_NoAssociation", "\"WorkAssociationId\" IS NULL");
                table.CheckConstraint("CK_Responsibilities_Origin", "(\"OriginKind\"=1 AND \"CreatedByAccountId\" IS NULL) OR (\"OriginKind\"=2 AND \"CreatedByAccountId\" IS NOT NULL AND \"CreatedRecordedAtUtc\" IS NOT NULL)");
                table.CheckConstraint("CK_Responsibilities_Target", "\"TargetKind\" BETWEEN 1 AND 8 AND ((\"TargetKind\"=0 AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=0)\nOR (\"TargetKind\"=1 AND \"TargetOrganizationId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\"=2 AND \"TargetTerminalId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\" IN (3,4) AND \"TargetTerminalId\" IS NOT NULL AND \"TargetLocationId\" IS NOT NULL AND \"TargetOrganizationId\" IS NULL AND \"TargetPositionId\" IS NULL AND \"TargetAssetId\" IS NULL AND \"TargetInstallationId\" IS NULL AND ((\"TargetKind\"=3 AND \"TargetRevisionNumber\" IS NULL) OR (\"TargetKind\"=4 AND \"TargetRevisionNumber\" IS NOT NULL AND \"TargetRevisionNumber\">0)))\nOR (\"TargetKind\" IN (5,6) AND \"TargetTerminalId\" IS NOT NULL AND \"TargetPositionId\" IS NOT NULL AND \"TargetOrganizationId\" IS NULL AND \"TargetLocationId\" IS NULL AND \"TargetAssetId\" IS NULL AND \"TargetInstallationId\" IS NULL AND ((\"TargetKind\"=5 AND \"TargetRevisionNumber\" IS NULL) OR (\"TargetKind\"=6 AND \"TargetRevisionNumber\" IS NOT NULL AND \"TargetRevisionNumber\">0)))\nOR (\"TargetKind\"=7 AND \"TargetAssetId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1)\nOR (\"TargetKind\"=8 AND \"TargetInstallationId\" IS NOT NULL AND num_nonnulls(\"TargetOrganizationId\",\"TargetTerminalId\",\"TargetLocationId\",\"TargetPositionId\",\"TargetAssetId\",\"TargetInstallationId\",\"TargetRevisionNumber\")=1))");
                table.CheckConstraint("CK_Responsibilities_Time", "isfinite(\"ObservedAtUtc\") AND (\"CreatedRecordedAtUtc\" IS NULL OR isfinite(\"CreatedRecordedAtUtc\"))");
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_AssetInstallations_TargetInstallatio~",
                    column: x => x.TargetInstallationId,
                    principalSchema: "maintenance",
                    principalTable: "AssetInstallations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_AuditEvents_CreationAuditEventId",
                    column: x => x.CreationAuditEventId,
                    principalSchema: "maintenance",
                    principalTable: "AuditEvents",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_FunctionalPositionRevisions_TargetTe~",
                    columns: x => new { x.TargetTerminalId, x.TargetPositionId, x.TargetRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositionRevisions",
                    principalColumns: PositionRevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_FunctionalPositions_TargetTerminalId~",
                    columns: x => new { x.TargetTerminalId, x.TargetPositionId },
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositions",
                    principalColumns: ScopedIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_LocationRevisions_TargetTerminalId_T~",
                    columns: x => new { x.TargetTerminalId, x.TargetLocationId, x.TargetRevisionNumber },
                    principalSchema: "maintenance",
                    principalTable: "LocationRevisions",
                    principalColumns: LocationRevisionColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_Locations_TargetTerminalId_TargetLoc~",
                    columns: x => new { x.TargetTerminalId, x.TargetLocationId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: ScopedIdColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_Organizations_TargetOrganizationId",
                    column: x => x.TargetOrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_Organizations_WorkOrganizationId",
                    column: x => x.WorkOrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_PhysicalAssets_TargetAssetId",
                    column: x => x.TargetAssetId,
                    principalSchema: "maintenance",
                    principalTable: "PhysicalAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_Terminals_TargetTerminalId",
                    column: x => x.TargetTerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecordResponsibilities_Terminals_WorkTerminalId",
                    column: x => x.WorkTerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_CorrelationId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "CorrelationId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_ScopeOrganizationId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "ScopeOrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_ScopeTerminalId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "ScopeTerminalId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_TargetAssetId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "TargetAssetId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_TargetInstallationId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "TargetInstallationId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_TargetOrganizationId",
            schema: "maintenance",
            table: "AuditEvents",
            column: "TargetOrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_TargetTerminalId_TargetLocationId_TargetRevisio~",
            schema: "maintenance",
            table: "AuditEvents",
            columns: TargetLocationRevisionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AuditEvents_TargetTerminalId_TargetPositionId_TargetRevisio~",
            schema: "maintenance",
            table: "AuditEvents",
            columns: TargetPositionRevisionColumns);

        migrationBuilder.CreateIndex(
            name: "UX_Audit_ActorTransaction",
            schema: "maintenance",
            table: "AuditEvents",
            column: "DatabaseTransactionId",
            unique: true,
            filter: "\"EventKind\"=1");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_CreationAuditEventId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "CreationAuditEventId");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_TargetAssetId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "TargetAssetId");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_TargetInstallationId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "TargetInstallationId");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_TargetOrganizationId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "TargetOrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_TargetTerminalId_TargetLocationId_Ta~",
            schema: "maintenance",
            table: "RecordResponsibilities",
            columns: TargetLocationRevisionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_TargetTerminalId_TargetPositionId_Ta~",
            schema: "maintenance",
            table: "RecordResponsibilities",
            columns: TargetPositionRevisionColumns);

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_WorkOrganizationId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "WorkOrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_RecordResponsibilities_WorkTerminalId",
            schema: "maintenance",
            table: "RecordResponsibilities",
            column: "WorkTerminalId");

        migrationBuilder.CreateIndex(
            name: "UX_Responsibilities_Target",
            schema: "maintenance",
            table: "RecordResponsibilities",
            columns: TargetIdentityColumns,
            unique: true)
            .Annotation("Npgsql:NullsDistinct", false);
        migrationBuilder.Sql(RecordAuditCrossContextIntegrity);
        migrationBuilder.Sql(LegacyRows + LegacyAuditInsert);
        migrationBuilder.Sql(LegacyRows + LegacyResponsibilityInsert);
        migrationBuilder.Sql(RecordActorProtocol);
        migrationBuilder.Sql(RecordCaptureProtocol);
        migrationBuilder.Sql(RecordCaptureTriggers);
        migrationBuilder.Sql(RecordAuditPrivileges);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Record responsibility and audit history cannot be dropped.");
}
