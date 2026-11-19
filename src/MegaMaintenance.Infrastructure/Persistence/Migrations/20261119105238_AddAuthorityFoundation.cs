using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddAuthorityFoundation : Migration
{
    private static readonly string[] AssociationIdentityColumns = new[] { "Id", "OrganizationId", "TerminalId" };
    private static readonly string[] PermissionSelectorColumns = new[] { "TerminalGrantId", "OperationKey", "ResourceSelectorKind", "ResourceKind", "ResourceId" };
    private static readonly string[] AssociationBindingColumns = new[] { "AssociationId", "OrganizationId", "TerminalId" };
    private static readonly string[] LiveGrantScopeColumns = new[] { "AccountId", "TerminalId", "ScopeKind", "OrganizationId", "AccessMode", "AssociationId" };
    private static readonly string[] CurrentGrantScopeColumns = new[] { "AccountId", "TerminalId", "ScopeKind", "OrganizationId", "AccessMode" };

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var operation in new EnforceRecordAuditMembership().UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>())
            migrationBuilder.Sql(operation.Sql);
        migrationBuilder.Sql(AuthorityPreflight);
        migrationBuilder.AddColumn<int>(
            name: "AuthorityOperationCode",
            schema: "maintenance",
            table: "AuditEvents",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "AuthoritySourcePermissionGrantId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AuthorityTargetKind",
            schema: "maintenance",
            table: "AuditEvents",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<Guid>(
            name: "DelegationAuthorityPermissionGrantId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TargetAssociationId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TargetMembershipAccountId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TargetPermissionGrantId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TargetTerminalGrantId",
            schema: "maintenance",
            table: "AuditEvents",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AccountOrganizationMemberships",
            schema: "maintenance",
            columns: table => new
            {
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountOrganizationMemberships", x => x.AccountId);
                table.CheckConstraint("CK_Membership_Id", "\"AccountId\"<>'00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Membership_Time", "isfinite(\"RecordedAtUtc\") AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"RecordedAtUtc\"))");
                table.ForeignKey(
                    name: "FK_AccountOrganizationMemberships_Organizations_OrganizationId",
                    column: x => x.OrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OrganizationTerminalAssociations",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: false),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                ValidFromUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                ValidUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RecordedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                SourceEvidenceReference = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OrganizationTerminalAssociations", x => x.Id);
                table.UniqueConstraint("AK_OrganizationTerminalAssociations_Id_OrganizationId_Terminal~", x => new { x.Id, x.OrganizationId, x.TerminalId });
                table.CheckConstraint("CK_Association_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Association_Time", "isfinite(\"ValidFromUtc\") AND isfinite(\"RecordedAtUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"ValidFromUtc\"))");
                table.ForeignKey(
                    name: "FK_OrganizationTerminalAssociations_Organizations_Organization~",
                    column: x => x.OrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OrganizationTerminalAssociations_Terminals_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AccountPermissionGrants",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TerminalGrantId = table.Column<Guid>(type: "uuid", nullable: false),
                OperationKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                ResourceSelectorKind = table.Column<int>(type: "integer", nullable: false),
                ResourceKind = table.Column<int>(type: "integer", nullable: true),
                ResourceId = table.Column<Guid>(type: "uuid", nullable: true),
                MayDelegate = table.Column<bool>(type: "boolean", nullable: false),
                AssignmentKind = table.Column<int>(type: "integer", nullable: false),
                SourcePermissionGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                DelegationAuthorityPermissionGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                GrantedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                ValidUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                GrantAuditEventId = table.Column<Guid>(type: "uuid", nullable: false),
                SelectorAssetId = table.Column<Guid>(type: "uuid", nullable: true, computedColumnSql: "CASE WHEN \"ResourceKind\"=4 THEN \"ResourceId\" END", stored: true),
                SelectorInstallationId = table.Column<Guid>(type: "uuid", nullable: true, computedColumnSql: "CASE WHEN \"ResourceKind\"=5 THEN \"ResourceId\" END", stored: true),
                SelectorLocationId = table.Column<Guid>(type: "uuid", nullable: true, computedColumnSql: "CASE WHEN \"ResourceKind\"=2 THEN \"ResourceId\" END", stored: true),
                SelectorPositionId = table.Column<Guid>(type: "uuid", nullable: true, computedColumnSql: "CASE WHEN \"ResourceKind\"=3 THEN \"ResourceId\" END", stored: true),
                SelectorTerminalId = table.Column<Guid>(type: "uuid", nullable: true, computedColumnSql: "CASE WHEN \"ResourceKind\"=1 THEN \"ResourceId\" END", stored: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountPermissionGrants", x => x.Id);
                table.CheckConstraint("CK_PermissionGrant_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_PermissionGrant_NoSelfSource", "\"SourcePermissionGrantId\" IS DISTINCT FROM \"Id\" AND \"DelegationAuthorityPermissionGrantId\" IS DISTINCT FROM \"Id\"");
                table.CheckConstraint("CK_PermissionGrant_Selector", "(\"ResourceSelectorKind\"=1 AND \"ResourceKind\" IS NULL AND \"ResourceId\" IS NULL) OR (\"ResourceSelectorKind\"=2 AND \"ResourceKind\" IS NOT NULL AND \"ResourceKind\" BETWEEN 1 AND 5 AND \"ResourceId\" IS NOT NULL AND \"ResourceId\"<>'00000000-0000-0000-0000-000000000000'::uuid)");
                table.CheckConstraint("CK_PermissionGrant_Source", "(\"AssignmentKind\"=1 AND \"SourcePermissionGrantId\" IS NULL AND \"DelegationAuthorityPermissionGrantId\" IS NULL) OR (\"AssignmentKind\"=2 AND \"SourcePermissionGrantId\" IS NOT NULL AND \"DelegationAuthorityPermissionGrantId\" IS NULL) OR (\"AssignmentKind\" IN (3,4) AND \"SourcePermissionGrantId\" IS NOT NULL AND \"DelegationAuthorityPermissionGrantId\" IS NOT NULL)");
                table.CheckConstraint("CK_PermissionGrant_Time", "isfinite(\"GrantedAtUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"GrantedAtUtc\")) AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"GrantedAtUtc\"))");
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_AccountPermissionGrants_DelegationA~",
                    column: x => x.DelegationAuthorityPermissionGrantId,
                    principalSchema: "maintenance",
                    principalTable: "AccountPermissionGrants",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_AccountPermissionGrants_SourcePermi~",
                    column: x => x.SourcePermissionGrantId,
                    principalSchema: "maintenance",
                    principalTable: "AccountPermissionGrants",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_AssetInstallations_SelectorInstalla~",
                    column: x => x.SelectorInstallationId,
                    principalSchema: "maintenance",
                    principalTable: "AssetInstallations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_FunctionalPositions_SelectorPositio~",
                    column: x => x.SelectorPositionId,
                    principalSchema: "maintenance",
                    principalTable: "FunctionalPositions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_Locations_SelectorLocationId",
                    column: x => x.SelectorLocationId,
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_PhysicalAssets_SelectorAssetId",
                    column: x => x.SelectorAssetId,
                    principalSchema: "maintenance",
                    principalTable: "PhysicalAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountPermissionGrants_Terminals_SelectorTerminalId",
                    column: x => x.SelectorTerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "AccountTerminalGrants",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                AccountKind = table.Column<int>(type: "integer", nullable: false),
                RoleCode = table.Column<int>(type: "integer", nullable: false),
                ScopeKind = table.Column<int>(type: "integer", nullable: false),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                OrganizationId = table.Column<Guid>(type: "uuid", nullable: true),
                AssociationId = table.Column<Guid>(type: "uuid", nullable: true),
                AccessMode = table.Column<int>(type: "integer", nullable: false),
                ValidFromUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "statement_timestamp()"),
                ValidUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevokedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                HistoryFromUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                HistoryUntilUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                SourceKind = table.Column<int>(type: "integer", nullable: false),
                AuthoritySourcePermissionGrantId = table.Column<Guid>(type: "uuid", nullable: true),
                SourceAuditEventId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccountTerminalGrants", x => x.Id);
                table.CheckConstraint("CK_TerminalGrant_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_TerminalGrant_Mode", "(\"AccessMode\"=1 AND \"HistoryFromUtc\" IS NULL AND \"HistoryUntilUtc\" IS NULL) OR (\"AccessMode\"=2 AND \"HistoryFromUtc\" IS NOT NULL AND \"HistoryUntilUtc\" IS NOT NULL AND isfinite(\"HistoryFromUtc\") AND isfinite(\"HistoryUntilUtc\") AND \"HistoryUntilUtc\">\"HistoryFromUtc\" AND \"HistoryUntilUtc\"<=\"ValidFromUtc\")");
                table.CheckConstraint("CK_TerminalGrant_Role", "(\"AccountKind\"=2 AND \"RoleCode\" IN (1,2)) OR (\"AccountKind\"=1 AND \"RoleCode\" IN (3,4,5,6))");
                table.CheckConstraint("CK_TerminalGrant_Scope", "(\"ScopeKind\"=1 AND \"AccountKind\"=1 AND \"OrganizationId\" IS NULL AND \"AssociationId\" IS NULL) OR (\"ScopeKind\"=2 AND \"OrganizationId\" IS NOT NULL AND \"AssociationId\" IS NOT NULL)");
                table.CheckConstraint("CK_TerminalGrant_Source", "(\"SourceKind\"=1 AND \"AuthoritySourcePermissionGrantId\" IS NULL) OR (\"SourceKind\" IN (2,3) AND \"AuthoritySourcePermissionGrantId\" IS NOT NULL)");
                table.CheckConstraint("CK_TerminalGrant_Time", "isfinite(\"ValidFromUtc\") AND (\"ValidUntilUtc\" IS NULL OR (isfinite(\"ValidUntilUtc\") AND \"ValidUntilUtc\">\"ValidFromUtc\")) AND (\"RevokedAtUtc\" IS NULL OR (isfinite(\"RevokedAtUtc\") AND \"RevokedAtUtc\">=\"ValidFromUtc\"))");
                table.ForeignKey(
                    name: "FK_AccountTerminalGrants_AccountPermissionGrants_AuthoritySour~",
                    column: x => x.AuthoritySourcePermissionGrantId,
                    principalSchema: "maintenance",
                    principalTable: "AccountPermissionGrants",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountTerminalGrants_OrganizationTerminalAssociations_Asso~",
                    columns: x => new { x.AssociationId, x.OrganizationId, x.TerminalId },
                    principalSchema: "maintenance",
                    principalTable: "OrganizationTerminalAssociations",
                    principalColumns: AssociationIdentityColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountTerminalGrants_Organizations_OrganizationId",
                    column: x => x.OrganizationId,
                    principalSchema: "maintenance",
                    principalTable: "Organizations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_AccountTerminalGrants_Terminals_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Audit_AuthorityTarget",
            schema: "maintenance",
            table: "AuditEvents",
            sql: "(\"AuthorityTargetKind\"=0 AND num_nonnulls(\"TargetAssociationId\",\"TargetMembershipAccountId\",\"TargetTerminalGrantId\",\"TargetPermissionGrantId\",\"AuthorityOperationCode\",\"AuthoritySourcePermissionGrantId\",\"DelegationAuthorityPermissionGrantId\")=0)\nOR (\"TargetKind\"=0 AND \"RelatedResponsibilityId\" IS NULL AND \"ActorKind\"=2 AND \"Outcome\"=2 AND \"ReasonCode\"=0 AND \"ScopeTerminalId\" IS NOT NULL\n    AND ((\"AuthorityTargetKind\"=1 AND \"EventKind\"=15 AND \"TargetAssociationId\" IS NOT NULL AND \"ScopeOrganizationId\" IS NOT NULL AND num_nonnulls(\"TargetAssociationId\",\"TargetMembershipAccountId\",\"TargetTerminalGrantId\",\"TargetPermissionGrantId\")=1 AND \"AuthorityOperationCode\" IS NULL)\n      OR (\"AuthorityTargetKind\"=2 AND \"EventKind\" IN (12,13) AND \"TargetTerminalGrantId\" IS NOT NULL AND num_nonnulls(\"TargetAssociationId\",\"TargetMembershipAccountId\",\"TargetTerminalGrantId\",\"TargetPermissionGrantId\")=1 AND \"AuthorityOperationCode\" IS NULL)\n      OR (\"AuthorityTargetKind\"=3 AND \"EventKind\" IN (10,11) AND \"TargetPermissionGrantId\" IS NOT NULL AND num_nonnulls(\"TargetAssociationId\",\"TargetMembershipAccountId\",\"TargetTerminalGrantId\",\"TargetPermissionGrantId\")=1 AND \"AuthorityOperationCode\" IS NOT NULL AND \"AuthorityOperationCode\" BETWEEN 1 AND 16)))\nOR (\"AuthorityTargetKind\"=4 AND \"EventKind\"=15 AND \"TargetKind\"=0 AND \"RelatedResponsibilityId\" IS NULL AND \"ActorKind\"=2 AND \"Outcome\"=2 AND \"ReasonCode\"=0 AND \"ScopeOrganizationId\" IS NOT NULL AND \"ScopeTerminalId\" IS NULL AND \"TargetMembershipAccountId\" IS NOT NULL AND num_nonnulls(\"TargetAssociationId\",\"TargetMembershipAccountId\",\"TargetTerminalGrantId\",\"TargetPermissionGrantId\",\"AuthorityOperationCode\",\"AuthoritySourcePermissionGrantId\",\"DelegationAuthorityPermissionGrantId\")=1)");

        migrationBuilder.CreateIndex(
            name: "IX_AccountOrganizationMemberships_OrganizationId",
            schema: "maintenance",
            table: "AccountOrganizationMemberships",
            column: "OrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_DelegationAuthorityPermissionGrantId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "DelegationAuthorityPermissionGrantId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SelectorAssetId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SelectorAssetId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SelectorInstallationId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SelectorInstallationId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SelectorLocationId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SelectorLocationId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SelectorPositionId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SelectorPositionId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SelectorTerminalId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SelectorTerminalId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountPermissionGrants_SourcePermissionGrantId",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "SourcePermissionGrantId");

        migrationBuilder.CreateIndex(
            name: "UX_PermissionGrant_LiveSelector",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            columns: PermissionSelectorColumns,
            unique: true,
            filter: "\"RevokedAtUtc\" IS NULL")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_AccountTerminalGrants_AssociationId_OrganizationId_Terminal~",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            columns: AssociationBindingColumns);

        migrationBuilder.CreateIndex(
            name: "IX_AccountTerminalGrants_AuthoritySourcePermissionGrantId",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            column: "AuthoritySourcePermissionGrantId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountTerminalGrants_OrganizationId",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            column: "OrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_AccountTerminalGrants_TerminalId",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            column: "TerminalId");

        migrationBuilder.CreateIndex(
            name: "UX_TerminalGrant_CustomerCurrent",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            column: "AccountId",
            unique: true,
            filter: "\"AccountKind\"=2 AND \"AccessMode\"=1 AND \"RevokedAtUtc\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "UX_TerminalGrant_CurrentScope",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            columns: CurrentGrantScopeColumns,
            unique: true,
            filter: "\"RevokedAtUtc\" IS NULL AND \"AccessMode\"=1")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "UX_TerminalGrant_LiveScope",
            schema: "maintenance",
            table: "AccountTerminalGrants",
            columns: LiveGrantScopeColumns,
            unique: true,
            filter: "\"RevokedAtUtc\" IS NULL")
            .Annotation("Npgsql:NullsDistinct", false);

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationTerminalAssociations_OrganizationId",
            schema: "maintenance",
            table: "OrganizationTerminalAssociations",
            column: "OrganizationId");

        migrationBuilder.CreateIndex(
            name: "IX_OrganizationTerminalAssociations_TerminalId",
            schema: "maintenance",
            table: "OrganizationTerminalAssociations",
            column: "TerminalId");

        migrationBuilder.AddForeignKey(
            name: "FK_AccountPermissionGrants_AccountTerminalGrants_TerminalGrant~",
            schema: "maintenance",
            table: "AccountPermissionGrants",
            column: "TerminalGrantId",
            principalSchema: "maintenance",
            principalTable: "AccountTerminalGrants",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
        migrationBuilder.Sql(AuthorityIntegrity);
        migrationBuilder.Sql(AuthorityPolicy);
        migrationBuilder.Sql(AuthorityLiveSource);
        migrationBuilder.Sql(AuthorityWriteGuard);
        migrationBuilder.Sql(AuthorityCapture);
        migrationBuilder.Sql(AuthorityAuditGuard);
        migrationBuilder.Sql(AuthorityTriggers);
        migrationBuilder.Sql(AuthorityPrivileges);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Authority and audit history must not be reverted.");
    }
}
