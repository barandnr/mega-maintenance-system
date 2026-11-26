-- Run with psql -X as the direct bootstrap superuser, after C2a on the marked synthetic database.
\set ON_ERROR_STOP on

BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

\ir inventory-read-audit-isolated-target.sql

DO $prepare_inventory_read_roles$
DECLARE
    append_name CONSTANT name := 'mega_inventory_read_append_owner';
    facade_name CONSTANT name := 'mega_inventory_read_facade_owner';
    operator_oid oid := current_user::regrole;
    ddl_owner oid;
    ddl_login name;
    role_name name;
    principal oid;
BEGIN
    IF current_user <> session_user OR NOT EXISTS (
        SELECT 1 FROM pg_roles WHERE oid = operator_oid AND rolsuper AND rolcanlogin) THEN
        RAISE EXCEPTION 'Connect directly as the isolated cluster bootstrap superuser.' USING ERRCODE = '42501';
    END IF;

    SELECT c.relowner, r.rolname INTO ddl_owner, ddl_login
    FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner
    WHERE c.oid = to_regclass('maintenance."AuditEvents"') AND c.relkind = 'r' AND r.rolcanlogin
        AND NOT (r.rolsuper OR r.rolcreaterole OR r.rolreplication OR r.rolbypassrls);
    IF ddl_owner IS NULL OR to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NULL
        OR NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = to_regclass('maintenance."__EFMigrationsHistory"')
            AND relowner = ddl_owner AND relkind = 'r') THEN
        RAISE EXCEPTION 'The existing restricted audit DDL owner and C2a predecessor are required.' USING ERRCODE = '42501';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM maintenance."__EFMigrationsHistory"
            WHERE "MigrationId" = '20261123141000_AddAuthorizationLockInfrastructure')
        OR EXISTS (SELECT 1 FROM maintenance."__EFMigrationsHistory"
            WHERE "MigrationId" = '20261125123000_AddProtectedInventoryReadAudit')
        OR to_regclass('maintenance."InventoryReadAuditDetails"') IS NOT NULL
        OR to_regclass('maintenance.inventory_read_attempt_nonce') IS NOT NULL
        OR EXISTS (SELECT 1 FROM pg_proc WHERE pronamespace = 'maintenance'::regnamespace
            AND proname IN ('append_inventory_read', 'inventory_read_require_complete', 'inventory_read_receipt_guard')) THEN
        RAISE EXCEPTION 'Inventory read roles can only be prepared against the pending migration.' USING ERRCODE = '42501';
    END IF;

    FOREACH role_name IN ARRAY ARRAY[append_name, facade_name] LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = role_name) THEN
            EXECUTE format('CREATE ROLE %I NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS', role_name);
        END IF;
        SELECT oid INTO principal FROM pg_authid WHERE rolname = role_name AND rolpassword IS NULL
            AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls);
        IF principal IS NULL
            OR EXISTS (SELECT 1 FROM pg_db_role_setting WHERE setrole = principal)
            OR EXISTS (SELECT 1 FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass AND refobjid = principal
                AND dbid IN (0, (SELECT oid FROM pg_database WHERE datname = current_database())))
            OR has_database_privilege(principal, current_database(), 'CREATE,TEMPORARY')
            OR has_parameter_privilege(principal, 'session_replication_role', 'SET,ALTER SYSTEM')
            OR EXISTS (SELECT 1 FROM pg_namespace n
                WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                    AND has_schema_privilege(principal, n.oid, 'CREATE'))
            OR EXISTS (SELECT 1 FROM pg_auth_members m WHERE (m.member = principal OR m.roleid = principal OR m.grantor = principal)
                AND NOT (role_name = append_name AND m.roleid = principal AND m.member = ddl_owner
                    AND m.grantor = operator_oid AND m.set_option AND NOT (m.inherit_option OR m.admin_option))) THEN
            RAISE EXCEPTION 'Unexpected inventory read role attributes, privileges, configuration or memberships.'
                USING ERRCODE = '42501';
        END IF;
    END LOOP;

    IF NOT EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = to_regrole(append_name)) THEN
        -- A fresh membership defaults to SET TRUE and ADMIN FALSE. INHERIT is explicitly disabled.
        EXECUTE format('GRANT %I TO %I WITH INHERIT FALSE GRANTED BY CURRENT_USER', append_name, ddl_login);
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = to_regrole(append_name) AND member = ddl_owner
        AND grantor = operator_oid AND set_option AND NOT (inherit_option OR admin_option)) THEN
        RAISE EXCEPTION 'The inventory read ownership transfer window has unexpected options.' USING ERRCODE = '42501';
    END IF;
END;
$prepare_inventory_read_roles$;

COMMIT;
