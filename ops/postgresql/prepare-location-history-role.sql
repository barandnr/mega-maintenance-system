-- Operator-only prerequisite; never run by EF or the runtime application.
-- psql ... -v ON_ERROR_STOP=1 -v migration_role=YOUR_MIGRATION_ROLE -f prepare-location-history-role.sql
-- Existing roles are validated, not silently repaired. No runtime membership is granted.
BEGIN;
DO $history$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_location_history_writer') THEN
        CREATE ROLE mega_location_history_writer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE
            NOINHERIT NOREPLICATION NOBYPASSRLS;
    ELSIF NOT EXISTS (
        SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_location_history_writer'
          AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
          AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls
    ) THEN
        RAISE EXCEPTION 'Existing location history role is unsafe; operator review required.';
    END IF;
END;
$history$;
DO $history$
BEGIN
    IF EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles r ON r.oid=m.member
              WHERE r.rolname='mega_location_history_writer') THEN
        RAISE EXCEPTION 'Location history owner must not inherit or SET ROLE to another role.';
    END IF;
END;
$history$;
GRANT mega_location_history_writer TO :"migration_role" WITH INHERIT FALSE, SET TRUE;
COMMIT;
