-- Run before and after every apply or retry, including when EF skips an applied migration.
-- psql -X -h 127.0.0.1 -p PORT -U MIGRATION_OWNER -d NAME_tests -f verify-authorization-lock-migration.sql
\set ON_ERROR_STOP on

BEGIN READ ONLY, ISOLATION LEVEL REPEATABLE READ;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

\ir authorization-lock-operator-target.sql

DO $verify_history$
DECLARE
    lock_migration CONSTANT text := '20261123141000_AddAuthorizationLockInfrastructure';
    identity_migrations CONSTANT text[] := ARRAY[
        '20261116055710_InitialIdentityStorage',
        '20261116074553_AddUserSessions'
    ];
    maintenance_migrations CONSTANT text[] := ARRAY[
        '20261116115544_InitialMaintenanceCore',
        '20261116132335_AddTerminalLocations',
        '20261117053448_AddLocationHistory',
        '20261117072527_AddPhysicalAssetIdentity',
        '20261117084707_AddFunctionalPositionRevisions',
        '20261117124406_AddAssetInstallationHistory',
        '20261118063039_AddRecordResponsibilityAudit',
        '20261118110508_SeparateRecordAuditRuntime',
        '20261118130110_EnforceRecordAuditMembership',
        '20261119105238_AddAuthorityFoundation'
    ];
    ddl_owner_oid oid;
    lock_history_count bigint;
    lock_guard_exists boolean;
BEGIN
    SELECT oid INTO ddl_owner_oid FROM pg_roles
    WHERE rolname = current_user AND rolcanlogin
        AND NOT (rolsuper OR rolcreaterole OR rolreplication OR rolbypassrls);

    IF current_user <> session_user OR ddl_owner_oid IS NULL THEN
        RAISE EXCEPTION 'Connect directly as the restricted Identity and Maintenance migration login to verify authorization locks.'
            USING ERRCODE = '42501';
    END IF;

    IF (SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname IN ('public', 'maintenance') AND c.relname = '__EFMigrationsHistory'
            AND c.relkind = 'r' AND c.relpersistence = 'p' AND c.relowner = ddl_owner_oid
            AND NOT (c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity)
            AND NOT EXISTS (SELECT 1 FROM pg_inherits WHERE inhrelid = c.oid OR inhparent = c.oid)
            AND NOT EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = c.oid)
            AND NOT EXISTS (SELECT 1 FROM pg_rewrite WHERE ev_class = c.oid)
            AND EXISTS (SELECT 1 FROM pg_constraint pk JOIN pg_attribute a ON a.attrelid = c.oid
                WHERE pk.conrelid = c.oid AND pk.contype = 'p' AND pk.convalidated AND pk.conkey = ARRAY[a.attnum]
                    AND a.attname = 'MigrationId' AND format_type(a.atttypid, a.atttypmod) = 'character varying(150)'
                    AND a.attnotnull)
            AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'ProductVersion'
                AND format_type(a.atttypid, a.atttypmod) = 'character varying(32)' AND a.attnotnull)) <> 2 THEN
        RAISE EXCEPTION 'Two separate EF migration histories with the expected shape and DDL ownership are required.'
            USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT unnest(identity_migrations)
        EXCEPT SELECT "MigrationId" FROM public."__EFMigrationsHistory"
    ) OR EXISTS (
        SELECT unnest(maintenance_migrations)
        EXCEPT SELECT "MigrationId" FROM maintenance."__EFMigrationsHistory"
    ) OR EXISTS (
        SELECT 1 FROM public."__EFMigrationsHistory"
        WHERE "MigrationId" = ANY (array_append(maintenance_migrations, lock_migration))
    ) OR EXISTS (
        SELECT 1 FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId" = ANY (identity_migrations)
    ) THEN
        RAISE EXCEPTION 'Identity A2 and Maintenance C1-A prerequisites are missing or in the wrong migration history.'
            USING ERRCODE = '42501';
    END IF;

    SELECT count(*) INTO lock_history_count
    FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId" = lock_migration;
    lock_guard_exists := to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NOT NULL;

    IF lock_history_count > 1 OR (lock_history_count = 1) IS DISTINCT FROM lock_guard_exists THEN
        RAISE EXCEPTION 'Authorization lock migration history and guard disagree; operator review required.'
            USING ERRCODE = '42501';
    END IF;
END;
$verify_history$;

\ir authorization-lock-catalog.sql

SELECT current_database() AS verified_database, current_user AS migration_owner,
    CASE WHEN to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NULL
        THEN 'ready for migration' ELSE 'installed' END AS authorization_lock_state;

COMMIT;
