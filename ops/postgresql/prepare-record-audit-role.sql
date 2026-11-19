-- Operator prerequisite, outside EF/runtime. Use only with the explicitly approved target cluster.
-- psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -v runtime_role=mega_app_runtime -f prepare-record-audit-role.sql
-- Both accounts must already exist. Never configure the API with the migration account.
BEGIN;
CREATE OR REPLACE FUNCTION pg_temp.prepare_record_audit_roles(migration_role name, runtime_role name) RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $prepare$
DECLARE
    writer_role CONSTANT name := 'mega_record_audit_writer';
    runtime_capability CONSTANT name := 'mega_record_audit_runtime';
    approved_runtime CONSTANT name := 'mega_app_runtime';
    membership_check CONSTANT text := 'MEMBER';
    denied_state CONSTANT text := '42501';
    phase integer;
    binding record;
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
    IF runtime_role IS DISTINCT FROM approved_runtime
        OR migration_role=runtime_role OR migration_role IN (writer_role,runtime_capability)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=migration_role)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=runtime_role AND rolcanlogin
            AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolreplication AND NOT rolbypassrls)
        OR NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname=runtime_capability AND NOT rolcanlogin
            AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole AND NOT rolinherit
            AND NOT rolreplication AND NOT rolbypassrls) THEN
        RAISE EXCEPTION 'Separate restricted runtime and migration accounts required.' USING ERRCODE=denied_state;
    END IF;
    IF EXISTS(SELECT 1 FROM pg_auth_members WHERE member=runtime_capability::regrole)
        -- Even before the protected memberships exist, nested members of either approved login are unsafe.
        OR EXISTS(SELECT 1 FROM pg_auth_members WHERE roleid IN (runtime_role::regrole,migration_role::regrole))
        OR pg_has_role(runtime_role,migration_role,membership_check)
        OR pg_has_role(runtime_role,writer_role,membership_check)
        OR pg_has_role(migration_role,runtime_capability,membership_check) THEN
        RAISE EXCEPTION 'Separate restricted runtime and migration accounts required.' USING ERRCODE=denied_state;
    END IF;
    -- Validate before AND after provisioning. Phase 1 permits zero existing grants; phase 2 requires one.
    -- Inspect pg_auth_members directly: pg_has_role alone cannot establish cardinality or ADMIN options.
    FOR phase IN 1..2 LOOP
        FOR binding IN
            SELECT writer_role::regrole::oid AS role_id,migration_role::regrole::oid AS member_id,
                false AS expected_inherit,true AS expected_set
            UNION ALL SELECT runtime_capability::regrole::oid,runtime_role::regrole::oid,true,false
        LOOP
            IF EXISTS(SELECT 1 FROM pg_auth_members m WHERE m.roleid=binding.role_id
                    AND (m.member<>binding.member_id OR m.admin_option
                        OR m.inherit_option<>binding.expected_inherit OR m.set_option<>binding.expected_set))
                OR (SELECT count(*) FROM pg_auth_members WHERE roleid=binding.role_id)>1
                OR (phase=2 AND NOT EXISTS(SELECT 1 FROM pg_auth_members WHERE roleid=binding.role_id))
                OR EXISTS(WITH RECURSIVE members(oid) AS (
                    SELECT binding.role_id UNION SELECT m.member FROM pg_auth_members m JOIN members p ON m.roleid=p.oid
                ) SELECT 1 FROM members WHERE oid NOT IN (binding.role_id,binding.member_id)) THEN
                RAISE EXCEPTION 'Unexpected record audit membership; operator review required.' USING ERRCODE=denied_state;
            END IF;
        END LOOP;
        IF phase=1 THEN
            EXECUTE format('GRANT %I TO %I WITH ADMIN FALSE, INHERIT FALSE, SET TRUE',writer_role,migration_role);
            -- Only the corrective migration grants this capability EXECUTE on the two actor facades.
            EXECUTE format('GRANT %I TO %I WITH ADMIN FALSE, INHERIT TRUE, SET FALSE',runtime_capability,runtime_role);
        END IF;
    END LOOP;
END;
$prepare$;
SELECT pg_temp.prepare_record_audit_roles(:'migration_role', :'runtime_role');
COMMIT;
