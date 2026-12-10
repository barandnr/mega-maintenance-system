using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddEquipmentRegistrationCommandLedger : Migration
{
    private static readonly string[] LocationKey = ["TerminalId", "Id"];
    private static readonly string[] CommandLocation = ["TerminalId", "LocationId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("SET LOCAL search_path = pg_catalog, pg_temp;");

        migrationBuilder.CreateTable(
            name: "EquipmentRegistrationCommands",
            schema: "maintenance",
            columns: table => new
            {
                CommandId = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "pg_catalog.gen_random_uuid()"),
                AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                KeyContractVersion = table.Column<short>(type: "smallint", nullable: false),
                KeyDigest = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                OperationIdentifier = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, collation: "C"),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                LocationId = table.Column<Guid>(type: "uuid", nullable: false),
                CanonicalPayloadVersion = table.Column<short>(type: "smallint", nullable: false),
                CanonicalPayloadDigest = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                OriginalSessionId = table.Column<Guid>(type: "uuid", nullable: false),
                DatabaseTransactionId = table.Column<ulong>(type: "xid8", nullable: false, defaultValueSql: "pg_catalog.pg_current_xact_id()"),
                CorrelationId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorAuditId = table.Column<Guid>(type: "uuid", nullable: false),
                AssetId = table.Column<Guid>(type: "uuid", nullable: true),
                InstallationId = table.Column<Guid>(type: "uuid", nullable: true),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp(6) with time zone", precision: 6, nullable: false, defaultValueSql: "pg_catalog.clock_timestamp()"),
                CompletedAtUtc = table.Column<DateTime>(type: "timestamp(6) with time zone", precision: 6, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EquipmentRegistrationCommands", x => x.CommandId);
                table.UniqueConstraint("AK_EquipmentRegistrationCommands_AccountId_KeyDigest", x => new { x.AccountId, x.KeyDigest });
                table.CheckConstraint("CK_EquipmentCommands_Completion", "num_nonnulls(\"AssetId\", \"InstallationId\", \"CompletedAtUtc\") IN (0, 3)");
                table.CheckConstraint("CK_EquipmentCommands_Digests", "octet_length(\"KeyDigest\") = 32 AND octet_length(\"CanonicalPayloadDigest\") = 32");
                table.CheckConstraint("CK_EquipmentCommands_Identity", "'00000000-0000-0000-0000-000000000000'::uuid NOT IN\n    (\"CommandId\", \"AccountId\", \"TerminalId\", \"LocationId\", \"OriginalSessionId\", \"CorrelationId\", \"ActorAuditId\")");
                table.CheckConstraint("CK_EquipmentCommands_Operation", "\"OperationIdentifier\" = 'personnel.asset.create-and-install'");
                table.CheckConstraint("CK_EquipmentCommands_Time", "isfinite(\"CreatedAtUtc\") AND (\"CompletedAtUtc\" IS NULL\n    OR (isfinite(\"CompletedAtUtc\") AND \"CompletedAtUtc\" >= \"CreatedAtUtc\"))");
                table.CheckConstraint("CK_EquipmentCommands_Versions", "\"KeyContractVersion\" = 1 AND \"CanonicalPayloadVersion\" = 1");
                table.ForeignKey(
                    name: "FK_EquipmentRegistrationCommands_AssetInstallations_Installati~",
                    column: x => x.InstallationId,
                    principalSchema: "maintenance",
                    principalTable: "AssetInstallations",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EquipmentRegistrationCommands_Locations_TerminalId_Location~",
                    columns: x => new { x.TerminalId, x.LocationId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: LocationKey,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_EquipmentRegistrationCommands_PhysicalAssets_AssetId",
                    column: x => x.AssetId,
                    principalSchema: "maintenance",
                    principalTable: "PhysicalAssets",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentRegistrationCommands_AssetId",
            schema: "maintenance",
            table: "EquipmentRegistrationCommands",
            column: "AssetId");

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentRegistrationCommands_DatabaseTransactionId",
            schema: "maintenance",
            table: "EquipmentRegistrationCommands",
            column: "DatabaseTransactionId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentRegistrationCommands_InstallationId",
            schema: "maintenance",
            table: "EquipmentRegistrationCommands",
            column: "InstallationId");

        migrationBuilder.CreateIndex(
            name: "IX_EquipmentRegistrationCommands_TerminalId_LocationId",
            schema: "maintenance",
            table: "EquipmentRegistrationCommands",
            columns: CommandLocation);

        migrationBuilder.Sql(IntegritySql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The equipment registration command ledger is a forward-only migration.");
}
