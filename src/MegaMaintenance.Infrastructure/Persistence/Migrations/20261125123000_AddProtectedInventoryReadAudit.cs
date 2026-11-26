using Microsoft.EntityFrameworkCore.Migrations;

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddProtectedInventoryReadAudit : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var authorizationCatalog = ReadSql("AuthorizationLockCatalog.sql");
        var preflight = ReadSql("InventoryReadAuditPreflight.sql");
        var inventoryCatalog = ReadSql("InventoryReadAuditCatalog.sql");

        migrationBuilder.Sql("""
            SET LOCAL search_path = pg_catalog, pg_temp;
            DO $migration_budget$
            DECLARE
                lock_budget bigint := (SELECT setting::bigint FROM pg_settings WHERE name = 'lock_timeout');
                statement_budget bigint := (SELECT setting::bigint FROM pg_settings WHERE name = 'statement_timeout');
            BEGIN
                IF lock_budget <= 0 OR statement_budget <= lock_budget THEN
                    RAISE EXCEPTION 'Set positive lock and greater statement timeouts before applying protected inventory read audit.'
                        USING ERRCODE = '42501';
                END IF;
                IF current_setting('transaction_isolation') <> 'read committed' THEN
                    RAISE EXCEPTION 'Protected inventory read audit requires READ COMMITTED for fresh catalog snapshots under its DDL locks.'
                        USING ERRCODE = '42501';
                END IF;
                IF to_regclass('maintenance."InventoryReadAuditDetails"') IS NOT NULL THEN
                    RAISE EXCEPTION 'Inventory read audit objects already exist outside the pending migration.'
                        USING ERRCODE = '42501';
                END IF;
            END;
            $migration_budget$;
            """);
        migrationBuilder.Sql(ReadSql("InventoryReadAuditIsolatedTarget.sql"));
        migrationBuilder.Sql(preflight);
        migrationBuilder.Sql(authorizationCatalog);
        migrationBuilder.Sql(inventoryCatalog);

        // Authorized transactions insert the actor event before changing an association. The FK to the
        // association needs SHARE ROW EXCLUSIVE. Npgsql can take the Maintenance history lock before Up.
        migrationBuilder.Sql("""
            LOCK TABLE ONLY maintenance."AuditEvents" IN ACCESS EXCLUSIVE MODE;
            LOCK TABLE ONLY maintenance."OrganizationTerminalAssociations" IN SHARE ROW EXCLUSIVE MODE;
            """);
        migrationBuilder.Sql(preflight);
        migrationBuilder.Sql(authorizationCatalog);
        migrationBuilder.Sql(inventoryCatalog);

        migrationBuilder.Sql(ReadSql("InventoryReadAuditInstall.sql"));
        migrationBuilder.Sql(authorizationCatalog);
        migrationBuilder.Sql(inventoryCatalog);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Protected inventory read audit is a forward-only migration.");

    private static string ReadSql(string name)
    {
        using var stream = typeof(AddProtectedInventoryReadAudit).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Migration SQL resource '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
