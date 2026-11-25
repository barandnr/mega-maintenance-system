-- Run explicitly as the existing trusted cluster bootstrap operator on an isolated synthetic cluster.
-- psql -X -h 127.0.0.1 -p PORT -U BOOTSTRAP_OPERATOR -d NAME_tests -v ON_ERROR_STOP=1 -f prepare-authorization-lock-role.sql
-- Run before the lock migration. Use verify-authorization-lock-migration.sql for repeat deployments.
\set ON_ERROR_STOP on

BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

\ir authorization-lock-operator-target.sql

DO $prepare$
DECLARE
    read_owner_oid oid;
BEGIN
    -- A non-superuser CREATEROLE login would automatically receive an ADMIN membership.
    IF current_user <> session_user OR NOT EXISTS (
        SELECT 1 FROM pg_roles WHERE rolname = current_user AND rolsuper AND rolcanlogin
    ) THEN
        RAISE EXCEPTION 'Connect directly as the trusted cluster bootstrap superuser before preparing the read owner.'
            USING ERRCODE = '42501';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mega_authorization_read_owner') THEN
        CREATE ROLE mega_authorization_read_owner
            NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
    END IF;

    SELECT oid INTO read_owner_oid FROM pg_authid
    WHERE rolname = 'mega_authorization_read_owner'
        AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls)
        AND rolpassword IS NULL;

    IF read_owner_oid IS NULL OR EXISTS (
        SELECT 1 FROM pg_auth_members
        WHERE roleid = read_owner_oid OR member = read_owner_oid OR grantor = read_owner_oid
    ) OR EXISTS (
        SELECT 1 FROM pg_db_role_setting WHERE setrole = read_owner_oid
    ) THEN
        RAISE EXCEPTION 'Unexpected authorization read owner attributes, configuration or memberships; operator review required.'
            USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass AND refobjid = read_owner_oid
    ) THEN
        RAISE EXCEPTION 'Authorization read owner has existing dependencies. Verify an installed migration or request operator review.'
            USING ERRCODE = '42501';
    END IF;
END;
$prepare$;

COMMIT;
