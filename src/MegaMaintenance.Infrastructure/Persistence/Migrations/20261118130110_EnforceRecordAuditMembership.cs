using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class EnforceRecordAuditMembership : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DO $membership$
            DECLARE writer oid; runtime oid; api_account oid; migration_account oid:=current_user::regrole;
                binding record; principal record;
            BEGIN
                SELECT oid INTO writer FROM pg_roles WHERE rolname='mega_record_audit_writer'
                    AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                    AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls;
                SELECT oid INTO runtime FROM pg_roles WHERE rolname='mega_record_audit_runtime'
                    AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                    AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls;
                SELECT oid INTO api_account FROM pg_roles WHERE rolname='mega_app_runtime' AND rolcanlogin
                    AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication AND NOT rolbypassrls;
                IF writer IS NULL OR runtime IS NULL OR api_account IS NULL
                    OR migration_account IN (writer,runtime,api_account)
                    OR EXISTS(SELECT 1 FROM pg_auth_members WHERE member IN (writer,runtime)) THEN
                    RAISE EXCEPTION 'Restricted record audit roles and approved API login required.' USING ERRCODE='42501';
                END IF;
                -- One grant row, one approved member and exact options. No zero-member migration state is accepted.
                FOR binding IN SELECT writer AS role_id,migration_account AS member_id,
                        false AS expected_inherit,true AS expected_set
                    UNION ALL SELECT runtime,api_account,true,false
                LOOP
                    IF (SELECT count(*) FROM pg_auth_members WHERE roleid=binding.role_id)<>1
                        OR EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.roleid=binding.role_id
                            AND (m.member<>binding.member_id OR m.admin_option
                                OR m.inherit_option<>binding.expected_inherit OR m.set_option<>binding.expected_set))
                        OR EXISTS(WITH RECURSIVE members(oid) AS (
                            SELECT binding.role_id UNION SELECT m.member FROM pg_auth_members m JOIN members p ON m.roleid=p.oid
                        ) SELECT 1 FROM members WHERE oid NOT IN (binding.role_id,binding.member_id)) THEN
                        RAISE EXCEPTION 'Unexpected record audit membership; operator review required.' USING ERRCODE='42501';
                    END IF;
                END LOOP;
                -- Recheck the earlier recursive authority/ACL safeguards; exact membership does not replace these checks.
                FOR principal IN WITH RECURSIVE members(oid) AS (
                        SELECT runtime UNION SELECT m.member FROM pg_auth_members m JOIN members p ON m.roleid=p.oid
                    ) SELECT r.oid,r.rolsuper,r.rolcreatedb,r.rolcreaterole,r.rolreplication,r.rolbypassrls
                    FROM pg_roles r JOIN members m ON m.oid=r.oid LOOP
                    IF principal.rolsuper OR principal.rolcreatedb OR principal.rolcreaterole
                        OR principal.rolreplication OR principal.rolbypassrls
                        OR pg_has_role(principal.oid,migration_account,'MEMBER')
                        OR pg_has_role(principal.oid,writer,'MEMBER')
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
            $membership$;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Exact record audit membership must not be reverted.");
    }
}
