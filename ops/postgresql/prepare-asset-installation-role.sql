-- Operator prerequisite. EF and runtime never execute this script.
-- psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -f prepare-asset-installation-role.sql
BEGIN;
DO $role$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_asset_installation_writer') THEN
        CREATE ROLE mega_asset_installation_writer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
            NOINHERIT NOREPLICATION NOBYPASSRLS;
    ELSIF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_asset_installation_writer'
        AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
        AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls) THEN
        RAISE EXCEPTION 'Existing installation writer is unsafe; operator review required.' USING ERRCODE='42501';
    END IF;
    IF EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles r ON r.oid=m.member
        WHERE r.rolname='mega_asset_installation_writer') THEN
        RAISE EXCEPTION 'Installation writer must not be a member of another role.' USING ERRCODE='42501';
    END IF;
END;
$role$;
GRANT mega_asset_installation_writer TO :"migration_role" WITH INHERIT FALSE, SET TRUE;
COMMIT;
