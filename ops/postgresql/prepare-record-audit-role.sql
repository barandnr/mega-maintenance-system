-- Operator prerequisite, outside EF/runtime. Use only with the explicitly approved target cluster.
-- psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -f prepare-record-audit-role.sql
BEGIN;
DO $role$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_record_audit_writer') THEN
        CREATE ROLE mega_record_audit_writer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
            NOINHERIT NOREPLICATION NOBYPASSRLS;
    ELSIF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_record_audit_writer'
        AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
        AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls) THEN
        RAISE EXCEPTION 'Existing record audit writer is unsafe; operator review required.' USING ERRCODE='42501';
    END IF;
    IF EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members WHERE member='mega_record_audit_writer'::regrole) THEN
        RAISE EXCEPTION 'Record audit writer must not inherit another role.' USING ERRCODE='42501';
    END IF;
END;
$role$;
GRANT mega_record_audit_writer TO :"migration_role" WITH INHERIT FALSE, SET TRUE;
COMMIT;
