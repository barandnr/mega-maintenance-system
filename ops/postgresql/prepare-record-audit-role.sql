-- Operator prerequisite, outside EF/runtime. Use only with the explicitly approved target cluster.
-- psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -v runtime_role=YOUR_RUNTIME_LOGIN -f prepare-record-audit-role.sql
-- Both accounts must already exist. Never configure the API with the migration account.
BEGIN;
CREATE OR REPLACE FUNCTION pg_temp.prepare_record_audit_roles(migration_role name, runtime_role name) RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $prepare$
DECLARE
    writer_role CONSTANT name := 'mega_record_audit_writer';
    runtime_capability CONSTANT name := 'mega_record_audit_runtime';
    membership_check CONSTANT text := 'MEMBER';
    denied_state CONSTANT text := '42501';
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=writer_role) THEN
        EXECUTE format('CREATE ROLE %I NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS',writer_role);
    ELSIF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=writer_role
        AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
        AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls) THEN
        RAISE EXCEPTION 'Existing record audit writer is unsafe; operator review required.' USING ERRCODE=denied_state;
    END IF;
    IF EXISTS(SELECT 1 FROM pg_auth_members WHERE member=writer_role::regrole) THEN
        RAISE EXCEPTION 'Record audit writer must not inherit another role.' USING ERRCODE=denied_state;
    END IF;
    IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=runtime_capability) THEN
        EXECUTE format('CREATE ROLE %I NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS',runtime_capability);
    END IF;
    IF migration_role=runtime_role OR migration_role IN (writer_role,runtime_capability)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=migration_role)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=runtime_role AND rolcanlogin
            AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication AND NOT rolbypassrls)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=runtime_capability AND NOT rolcanlogin
            AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolinherit
            AND NOT rolreplication AND NOT rolbypassrls)
        OR EXISTS(SELECT 1 FROM pg_auth_members WHERE member=runtime_capability::regrole)
        OR pg_has_role(runtime_role,migration_role,membership_check)
        OR pg_has_role(runtime_role,writer_role,membership_check)
        OR pg_has_role(migration_role,runtime_capability,membership_check) THEN
        RAISE EXCEPTION 'Separate restricted runtime and migration accounts required.' USING ERRCODE=denied_state;
    END IF;
    EXECUTE format('GRANT %I TO %I WITH INHERIT FALSE, SET TRUE',writer_role,migration_role);
    -- Only the corrective migration grants this capability EXECUTE on the two actor facades.
    EXECUTE format('GRANT %I TO %I WITH INHERIT TRUE, SET FALSE',runtime_capability,runtime_role);
END;
$prepare$;
SELECT pg_temp.prepare_record_audit_roles(:'migration_role', :'runtime_role');
COMMIT;
