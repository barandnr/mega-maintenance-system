using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class SeparateRecordAuditRuntime : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $separation$
            DECLARE runtime oid; principal record;
            BEGIN
                SELECT oid INTO runtime FROM pg_roles WHERE rolname='mega_record_audit_runtime'
                    AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                    AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls;
                IF runtime IS NULL OR EXISTS(SELECT 1 FROM pg_auth_members WHERE member=runtime)
                    OR pg_has_role(current_user,runtime,'MEMBER') THEN
                    RAISE EXCEPTION 'Prepare a separate restricted record audit runtime capability.' USING ERRCODE='42501';
                END IF;
                FOR principal IN WITH RECURSIVE members(oid) AS (
                        SELECT runtime UNION SELECT m.member FROM pg_auth_members m JOIN members p ON m.roleid=p.oid
                    ) SELECT r.oid,r.rolname,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,r.rolbypassrls
                    FROM pg_roles r JOIN members m ON m.oid=r.oid LOOP
                    IF principal.rolsuper OR principal.rolcreatedb OR principal.rolcreaterole
                        OR principal.rolreplication OR principal.rolbypassrls
                        OR pg_has_role(principal.oid,current_user::regrole,'MEMBER')
                        OR pg_has_role(principal.oid,'mega_record_audit_writer','MEMBER')
                        OR pg_has_role(principal.oid,'mega_location_history_writer','MEMBER')
                        OR pg_has_role(principal.oid,'mega_asset_installation_writer','MEMBER')
                        OR has_schema_privilege(principal.oid,'maintenance','CREATE')
                        OR EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                            WHERE n.nspname='maintenance' AND c.relname IN ('AuditEvents','RecordResponsibilities')
                              AND (c.relowner=principal.oid
                                OR has_table_privilege(principal.oid,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                                OR has_any_column_privilege(principal.oid,c.oid,'SELECT,INSERT,UPDATE,REFERENCES')))
                        OR EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                            WHERE n.nspname='maintenance' AND p.proname LIKE 'record_audit_%'
                              AND p.proname NOT IN ('record_audit_begin_actor','record_audit_assert_actor')
                              AND has_function_privilege(principal.oid,p.oid,'EXECUTE')) THEN
                        RAISE EXCEPTION 'Unsafe record audit runtime authority.' USING ERRCODE='42501';
                    END IF;
                END LOOP;
            END;
            $separation$;
            GRANT USAGE ON SCHEMA maintenance TO mega_record_audit_runtime;
            SET LOCAL ROLE mega_record_audit_writer;
            GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid),
                maintenance.record_audit_assert_actor() TO mega_record_audit_runtime;
            RESET ROLE;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Runtime role separation must not be reverted.");
    }
}
