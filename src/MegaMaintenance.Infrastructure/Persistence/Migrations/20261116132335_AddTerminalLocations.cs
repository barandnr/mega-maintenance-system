using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class AddTerminalLocations : Migration
{
    private static readonly string[] ParentKeyColumns = ["TerminalId", "Id"];
    private static readonly string[] ChildIndexColumns = ["TerminalId", "ParentId"];
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Locations",
            schema: "maintenance",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                TerminalId = table.Column<Guid>(type: "uuid", nullable: false),
                ParentId = table.Column<Guid>(type: "uuid", nullable: true),
                DisplayName = table.Column<string>(type: "text", nullable: false),
                CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Locations", x => x.Id);
                table.UniqueConstraint("AK_Locations_TerminalId_Id", x => new { x.TerminalId, x.Id });
                table.CheckConstraint("CK_Locations_DisplayName", "length(btrim(\"DisplayName\", U&'\\0009\\000A\\000B\\000C\\000D\\0020\\0085\\00A0\\1680\\2000\\2001\\2002\\2003\\2004\\2005\\2006\\2007\\2008\\2009\\200A\\2028\\2029\\202F\\205F\\3000')) > 0");
                table.CheckConstraint("CK_Locations_Id", "\"Id\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.CheckConstraint("CK_Locations_ParentId", "\"ParentId\" IS NULL OR (\"ParentId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ParentId\" <> \"Id\")");
                table.CheckConstraint("CK_Locations_TerminalId", "\"TerminalId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                table.ForeignKey(
                    name: "FK_Locations_Locations_TerminalId_ParentId",
                    columns: x => new { x.TerminalId, x.ParentId },
                    principalSchema: "maintenance",
                    principalTable: "Locations",
                    principalColumns: ParentKeyColumns,
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Locations_Terminals_TerminalId",
                    column: x => x.TerminalId,
                    principalSchema: "maintenance",
                    principalTable: "Terminals",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Locations_TerminalId_ParentId",
            schema: "maintenance",
            table: "Locations",
            columns: ChildIndexColumns);

        migrationBuilder.Sql("""
            CREATE FUNCTION maintenance.location_require_serializable() RETURNS trigger
            LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $location$
            BEGIN
                IF pg_catalog.current_setting('transaction_isolation') <> 'serializable' THEN
                    RAISE EXCEPTION USING ERRCODE = '25000',
                        MESSAGE = 'Location writes require a serializable transaction.';
                END IF;
                RETURN NULL;
            END;
            $location$;

            CREATE FUNCTION maintenance.location_keep_identity() RETURNS trigger
            LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $location$
            BEGIN
                IF NEW."Id" IS DISTINCT FROM OLD."Id"
                   OR NEW."TerminalId" IS DISTINCT FROM OLD."TerminalId"
                   OR NEW."CreatedAtUtc" IS DISTINCT FROM OLD."CreatedAtUtc" THEN
                    RAISE EXCEPTION USING ERRCODE = '23514', CONSTRAINT = 'CK_Locations_Immutable',
                        MESSAGE = 'Location identity, terminal and creation time are immutable.';
                END IF;
                RETURN NEW;
            END;
            $location$;

            CREATE FUNCTION maintenance.location_reject_cycle() RETURNS trigger
            LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $location$
            BEGIN
                IF EXISTS (
                    WITH RECURSIVE ancestors(id, terminal_id, parent_id) AS (
                        SELECT l."Id", l."TerminalId", l."ParentId"
                        FROM maintenance."Locations" AS l
                        JOIN location_changed_rows AS changed
                          ON changed."Id" = l."Id" AND changed."TerminalId" = l."TerminalId"
                        UNION ALL
                        SELECT parent."Id", parent."TerminalId", parent."ParentId"
                        FROM maintenance."Locations" AS parent
                        JOIN ancestors AS child
                          ON parent."Id" = child.parent_id AND parent."TerminalId" = child.terminal_id
                    ) CYCLE id SET is_cycle USING visited
                    SELECT 1 FROM ancestors WHERE is_cycle
                ) THEN
                    RAISE EXCEPTION USING ERRCODE = '23514', CONSTRAINT = 'CK_Locations_Acyclic',
                        MESSAGE = 'Location tree must be acyclic.';
                END IF;
                RETURN NULL;
            END;
            $location$;

            CREATE FUNCTION maintenance.location_forbid_removal() RETURNS trigger
            LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $location$
            BEGIN
                RAISE EXCEPTION USING ERRCODE = '42501',
                    MESSAGE = 'Location removal requires a separately approved workflow.';
            END;
            $location$;

            CREATE TRIGGER locations_serializable
                BEFORE INSERT OR UPDATE ON maintenance."Locations"
                FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_require_serializable();
            CREATE TRIGGER locations_immutable
                BEFORE UPDATE ON maintenance."Locations"
                FOR EACH ROW EXECUTE FUNCTION maintenance.location_keep_identity();
            CREATE TRIGGER locations_insert_acyclic
                AFTER INSERT ON maintenance."Locations"
                REFERENCING NEW TABLE AS location_changed_rows
                FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_reject_cycle();
            CREATE TRIGGER locations_update_acyclic
                AFTER UPDATE ON maintenance."Locations"
                REFERENCING NEW TABLE AS location_changed_rows
                FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_reject_cycle();
            CREATE TRIGGER locations_no_removal
                BEFORE DELETE OR TRUNCATE ON maintenance."Locations"
                FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_forbid_removal();
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Location rollback requires explicit approval and a data-preserving plan.");
    }
}
