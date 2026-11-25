using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddAuthorizationLockInfrastructure : Migration
{
    private const string ReadOwner = "mega_authorization_read_owner";
    private const string Marker = "c1_lock_only";
    private const string Trigger = "c1_authorization_lock_reject_update";
    private const string Guard = "maintenance.c1_reject_authorization_lock_update()";

    private static readonly (string Table, string ReadColumns)[] Targets =
    [
        ("public.\"AspNetUsers\"", "\"Id\""),
        ("public.\"UserSessions\"", "\"Id\", \"UserId\""),
        ("maintenance.\"AccountOrganizationMemberships\"", "\"AccountId\", \"OrganizationId\""),
        ("maintenance.\"OrganizationTerminalAssociations\"", "\"Id\", \"OrganizationId\", \"TerminalId\""),
        ("maintenance.\"AccountTerminalGrants\"", "\"Id\", \"AccountId\", \"TerminalId\", \"OrganizationId\", \"AssociationId\""),
        ("maintenance.\"AccountPermissionGrants\"", "\"Id\", \"TerminalGrantId\""),
        ("maintenance.\"TerminalLocationHistoryHeads\"", "\"TerminalId\""),
        ("maintenance.\"FunctionalPositions\"", "\"Id\", \"TerminalId\"")
    ];

    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var catalog = ReadCatalogAssertions();
        migrationBuilder.Sql("""
            SET LOCAL search_path = pg_catalog, pg_temp;
            DO $pending$
            DECLARE
                lock_budget bigint := (SELECT setting::bigint FROM pg_settings WHERE name = 'lock_timeout');
                statement_budget bigint := (SELECT setting::bigint FROM pg_settings WHERE name = 'statement_timeout');
            BEGIN
                IF lock_budget <= 0 OR statement_budget <= lock_budget THEN
                    RAISE EXCEPTION 'Set positive lock and statement timeouts on the migration connection before applying authorization locks.'
                        USING ERRCODE = '42501';
                END IF;
                PERFORM set_config('lock_timeout', current_setting('lock_timeout'), true);
                PERFORM set_config('statement_timeout', current_setting('statement_timeout'), true);
                IF to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NOT NULL THEN
                    RAISE EXCEPTION 'Authorization lock objects already exist without an applied migration.'
                        USING ERRCODE = '42501';
                END IF;
            END;
            $pending$;
            """);
        migrationBuilder.Sql(catalog);

        // Keep the approved order and recheck under the DDL locks. The operator also bounds the provider history
        // lock, which Npgsql can acquire before this migration body runs.
        foreach (var (table, _) in Targets)
            migrationBuilder.Sql($"LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE;");
        migrationBuilder.Sql(catalog);

        migrationBuilder.Sql($$"""
            CREATE FUNCTION {{Guard}} RETURNS trigger
            LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp
            AS $guard$BEGIN RAISE EXCEPTION 'The authorization lock column cannot be updated.' USING ERRCODE = '23514'; END;$guard$;
            REVOKE EXECUTE ON FUNCTION {{Guard}} FROM PUBLIC;
            """);
        foreach (var (table, _) in Targets)
            migrationBuilder.Sql($$"""
                ALTER TABLE {{table}} ADD COLUMN {{Marker}} boolean NOT NULL DEFAULT false;
                CREATE TRIGGER {{Trigger}} BEFORE UPDATE OF {{Marker}} ON {{table}}
                    FOR EACH STATEMENT EXECUTE FUNCTION {{Guard}};
                ALTER TABLE {{table}} ENABLE ALWAYS TRIGGER {{Trigger}};
                """);

        migrationBuilder.Sql($$"""
            GRANT USAGE ON SCHEMA maintenance TO {{ReadOwner}};
            DO $schema_usage$
            BEGIN
                -- Public may already supply USAGE without the DDL owner having schema grant authority.
                IF NOT has_schema_privilege('{{ReadOwner}}', 'public', 'USAGE') THEN
                    IF NOT has_schema_privilege(current_user, 'public', 'USAGE WITH GRANT OPTION') THEN
                        RAISE EXCEPTION 'The approved DDL login requires a public schema USAGE grant option when effective USAGE is missing.'
                            USING ERRCODE = '42501';
                    END IF;
                    GRANT USAGE ON SCHEMA public TO {{ReadOwner}};
                END IF;
            END;
            $schema_usage$;
            """);
        foreach (var (table, columns) in Targets)
            migrationBuilder.Sql($"GRANT SELECT ({columns}), UPDATE ({Marker}) ON TABLE {table} TO {ReadOwner};");

        migrationBuilder.Sql(catalog);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Authorization locks require an approved forward correction after access and transactions are drained.");

    private static string ReadCatalogAssertions()
    {
        using var stream = typeof(AddAuthorizationLockInfrastructure).Assembly.GetManifestResourceStream("AuthorizationLockCatalog.sql")
            ?? throw new InvalidOperationException("Authorization lock catalog assertions are missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
