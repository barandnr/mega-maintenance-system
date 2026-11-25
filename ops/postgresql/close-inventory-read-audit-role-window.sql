-- Run with psql -X as the same direct bootstrap superuser after every migration attempt.
\set ON_ERROR_STOP on

BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

\ir inventory-read-audit-isolated-target.sql

DO $close_inventory_read_window$
DECLARE
    append_name CONSTANT name := 'mega_inventory_read_append_owner';
    operator_oid oid := current_user::regrole;
    ddl_owner oid;
    ddl_login name;
BEGIN
    IF current_user <> session_user OR NOT EXISTS (
        SELECT 1 FROM pg_roles WHERE oid = operator_oid AND rolsuper AND rolcanlogin) THEN
        RAISE EXCEPTION 'Connect directly as the isolated cluster bootstrap superuser.' USING ERRCODE = '42501';
    END IF;

    SELECT c.relowner, r.rolname INTO ddl_owner, ddl_login
    FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner
    WHERE c.oid = to_regclass('maintenance."AuditEvents"') AND r.rolcanlogin
        AND NOT (r.rolsuper OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls);
    IF ddl_owner IS NULL OR to_regrole(append_name) IS NULL THEN
        RAISE EXCEPTION 'The inventory append owner and restricted audit DDL owner are required.' USING ERRCODE = '42501';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = to_regrole(append_name) AND member = ddl_owner
        AND (grantor <> operator_oid OR NOT set_option OR inherit_option OR admin_option)) THEN
        RAISE EXCEPTION 'Unexpected inventory read ownership transfer membership. Inspect its grantor and options.'
            USING ERRCODE = '42501';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = to_regrole(append_name) AND member = ddl_owner) THEN
        EXECUTE format('REVOKE %I FROM %I GRANTED BY CURRENT_USER RESTRICT', append_name, ddl_login);
    END IF;
    IF EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = to_regrole(append_name) AND member = ddl_owner) THEN
        RAISE EXCEPTION 'Inventory read ownership transfer membership is still open.' USING ERRCODE = '42501';
    END IF;
END;
$close_inventory_read_window$;

COMMIT;
