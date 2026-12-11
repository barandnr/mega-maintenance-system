-- Prepare the inert executor identity on the approved local pilot cluster.
-- This step can run before the ledger migration. No grants or login are enabled.
BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DO $prepare$
DECLARE
    executor_oid oid;
BEGIN
    IF current_database() <> 'mega_mvp_pilot'
        OR session_user <> 'mega_pilot_admin' OR current_user <> session_user
        OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper AND rolcanlogin)
        OR current_setting('server_version_num')::integer / 10000 <> 18
        OR pg_is_in_recovery() OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR EXISTS (SELECT 1 FROM pg_database WHERE NOT datistemplate AND datname NOT IN ('postgres', 'mega_mvp_pilot'))
        OR to_regclass('maintenance."PhysicalAssets"') IS NULL
        OR to_regprocedure('mvp_terminal_read.read_equipment(uuid,uuid,uuid,uuid,uuid)') IS NULL THEN
        RAISE EXCEPTION 'The approved isolated pilot and its direct bootstrap operator are required.'
            USING ERRCODE = '42501';
    END IF;

    IF to_regrole('mega_mvp_equipment_executor') IS NULL THEN
        CREATE ROLE mega_mvp_equipment_executor
            NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
    END IF;

    SELECT oid INTO executor_oid
    FROM pg_authid
    WHERE rolname = 'mega_mvp_equipment_executor' AND rolpassword IS NULL
        AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls);

    IF executor_oid IS NULL
        OR EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = executor_oid OR member = executor_oid OR grantor = executor_oid)
        OR EXISTS (SELECT 1 FROM pg_db_role_setting WHERE setrole = executor_oid)
        OR EXISTS (SELECT 1 FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass AND refobjid = executor_oid)
        OR has_any_column_privilege(executor_oid, 'maintenance."PhysicalAssets"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege(executor_oid, 'maintenance."AssetInstallations"', 'SELECT,INSERT,UPDATE,REFERENCES') THEN
        RAISE EXCEPTION 'The pilot executor must have no login, memberships, or object privileges.'
            USING ERRCODE = '42501';
    END IF;
END;
$prepare$;

COMMIT;
