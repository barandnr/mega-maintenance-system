-- Forward-only pilot migration chain. Use the isolated cluster's direct offline operator
-- after taking and verifying a cold backup. The three include files run in this transaction.
\set ON_ERROR_STOP on
BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '20s';

DO $target$
DECLARE
    history constant text[] := ARRAY[
        '20261116115544_InitialMaintenanceCore',
        '20261116132335_AddTerminalLocations',
        '20261117053448_AddLocationHistory',
        '20261117072527_AddPhysicalAssetIdentity',
        '20261117084707_AddFunctionalPositionRevisions',
        '20261117124406_AddAssetInstallationHistory',
        '20261118063039_AddRecordResponsibilityAudit',
        '20261118110508_SeparateRecordAuditRuntime',
        '20261118130110_EnforceRecordAuditMembership',
        '20261119105238_AddAuthorityFoundation'];
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin' OR current_user <> session_user
        OR inet_server_addr() IS NOT NULL OR inet_client_addr() IS NOT NULL OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR current_setting('server_version_num')::integer / 10000 <> 18
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR EXISTS (SELECT 1 FROM pg_database WHERE datname NOT IN ('template0','template1','postgres','mega_mvp_pilot'))
        OR (SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()) IS NOT NULL THEN
        RAISE EXCEPTION 'The dedicated, unmarked MVP pilot cluster and its offline operator are required.' USING ERRCODE = '42501';
    END IF;
    IF (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C")
            FROM maintenance."__EFMigrationsHistory") IS DISTINCT FROM history
        OR (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C")
            FROM public."__EFMigrationsHistory") IS DISTINCT FROM
            ARRAY['20261116055710_InitialIdentityStorage', '20261116074553_AddUserSessions']
        OR (SELECT relowner FROM pg_class WHERE oid = 'maintenance."__EFMigrationsHistory"'::regclass)
            IS DISTINCT FROM 'mega_pilot_migration'::regrole::oid
        OR (SELECT relowner FROM pg_class WHERE oid = 'public."__EFMigrationsHistory"'::regclass)
            IS DISTINCT FROM 'mega_pilot_admin'::regrole::oid
        OR to_regnamespace('mvp_pilot_migrations') IS NOT NULL
        OR to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NOT NULL
        OR to_regclass('maintenance."InventoryReadAuditDetails"') IS NOT NULL
        OR to_regclass('maintenance."EquipmentRegistrationCommands"') IS NOT NULL
        OR NOT EXISTS (SELECT 1 FROM pg_proc
            WHERE oid = 'maintenance.record_audit_append_guard()'::regprocedure
                AND proowner = 'mega_pilot_migration'::regrole AND NOT prosecdef
                AND md5(btrim(regexp_replace(prosrc, '[[:space:]]+', ' ', 'g'))) = '3d672cc5cdef32313984a0c61ada8c4a')
        OR to_regprocedure('mvp_terminal_read.read_equipment(uuid,uuid,uuid,uuid,uuid)') IS NULL
        OR EXISTS (SELECT 1 FROM maintenance."AuditEvents" a
            WHERE a."EventKind" = 17 AND NOT EXISTS
                (SELECT 1 FROM mvp_terminal_read.receipts r WHERE r.event_id = a."Id"
                    AND r.actor_id = a."ActorAccountId" AND r.transaction_id = a."DatabaseTransactionId"
                    AND r.correlation_id = a."CorrelationId")) THEN
        RAISE EXCEPTION 'The verified A2/C1-A history and pilot read audit predecessor are required.' USING ERRCODE = '42501';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mega_pilot_migration' AND rolcanlogin
            AND NOT (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls))
        OR pg_has_role('mega_app_runtime', 'mega_pilot_migration', 'MEMBER')
        OR NOT EXISTS (SELECT 1 FROM pg_authid r WHERE rolname = 'mega_mvp_equipment_executor' AND rolpassword IS NULL
            AND NOT (rolcanlogin OR rolsuper OR rolcreaterole OR rolcreatedb OR rolinherit OR rolreplication OR rolbypassrls)
            AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE r.oid IN (m.roleid,m.member,m.grantor))
            AND NOT EXISTS (SELECT 1 FROM pg_shdepend d WHERE d.refclassid = 'pg_authid'::regclass AND d.refobjid = r.oid)
            AND NOT EXISTS (SELECT 1 FROM pg_db_role_setting s WHERE s.setrole = r.oid))
        OR EXISTS (SELECT 1 FROM pg_roles WHERE rolname IN
            ('mega_authorization_read_owner','mega_inventory_read_append_owner','mega_inventory_read_facade_owner')) THEN
        RAISE EXCEPTION 'Unexpected pilot role state.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

CREATE TEMP TABLE mvp_pilot_prior_guard ON COMMIT DROP AS
    SELECT pg_get_functiondef('maintenance.record_audit_append_guard()'::regprocedure) AS definition;
CREATE ROLE mega_authorization_read_owner
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE mega_inventory_read_append_owner
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE mega_inventory_read_facade_owner
    NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
GRANT mega_inventory_read_append_owner TO mega_pilot_migration WITH INHERIT FALSE, SET TRUE, ADMIN FALSE;
CREATE SCHEMA mvp_pilot_migrations AUTHORIZATION mega_pilot_migration;

SET LOCAL ROLE mega_pilot_migration;
CREATE TABLE mvp_pilot_migrations.history (
    migration_id text PRIMARY KEY,
    installed_at_utc timestamptz NOT NULL DEFAULT clock_timestamp()
);
REVOKE ALL ON SCHEMA mvp_pilot_migrations FROM PUBLIC;
REVOKE ALL ON TABLE mvp_pilot_migrations.history FROM PUBLIC;

CREATE FUNCTION maintenance.c1_reject_authorization_lock_update() RETURNS trigger
LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp
AS $guard$BEGIN RAISE EXCEPTION 'The authorization lock column cannot be updated.' USING ERRCODE = '23514'; END;$guard$;
REVOKE EXECUTE ON FUNCTION maintenance.c1_reject_authorization_lock_update() FROM PUBLIC;
GRANT USAGE ON SCHEMA maintenance TO mega_authorization_read_owner;
RESET ROLE;

DO $locks$
DECLARE
    target record;
BEGIN
    FOR target IN SELECT * FROM (VALUES
        ('public."AspNetUsers"', '"Id"'),
        ('public."UserSessions"', '"Id", "UserId"'),
        ('maintenance."AccountOrganizationMemberships"', '"AccountId", "OrganizationId"'),
        ('maintenance."OrganizationTerminalAssociations"', '"Id", "OrganizationId", "TerminalId"'),
        ('maintenance."AccountTerminalGrants"', '"Id", "AccountId", "TerminalId", "OrganizationId", "AssociationId"'),
        ('maintenance."AccountPermissionGrants"', '"Id", "TerminalGrantId"'),
        ('maintenance."TerminalLocationHistoryHeads"', '"TerminalId"'),
        ('maintenance."FunctionalPositions"', '"Id", "TerminalId"')
    ) AS t(relation, read_columns) LOOP
        EXECUTE format('LOCK TABLE %s IN ACCESS EXCLUSIVE MODE', target.relation);
        EXECUTE format('ALTER TABLE %s ADD COLUMN c1_lock_only boolean NOT NULL DEFAULT false', target.relation);
        EXECUTE format('CREATE TRIGGER c1_authorization_lock_reject_update BEFORE UPDATE OF c1_lock_only ON %s
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.c1_reject_authorization_lock_update()', target.relation);
        EXECUTE format('ALTER TABLE %s ENABLE ALWAYS TRIGGER c1_authorization_lock_reject_update', target.relation);
        EXECUTE format('GRANT SELECT (%s), UPDATE (c1_lock_only) ON %s TO mega_authorization_read_owner',
            target.read_columns, target.relation);
    END LOOP;
END;
$locks$;

SET LOCAL ROLE mega_pilot_migration;
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-c2a-authorization-lock-v1');
LOCK TABLE ONLY maintenance."AuditEvents" IN ACCESS EXCLUSIVE MODE;
LOCK TABLE ONLY maintenance."OrganizationTerminalAssociations" IN SHARE ROW EXCLUSIVE MODE;
\ir inventory-read-audit-install.sql
RESET ROLE;
\ir mvp-pilot-inventory-audit-compatibility.sql
REVOKE mega_inventory_read_append_owner FROM mega_pilot_migration;

SET LOCAL ROLE mega_pilot_migration;
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-c2b-inventory-audit-v1');
\ir mvp-pilot-equipment-ledger-ddl.sql
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-d22-equipment-ledger-v1');
RESET ROLE;

DO $verify$
BEGIN
    IF (SELECT count(*) FROM pg_trigger WHERE tgname = 'c1_authorization_lock_reject_update' AND tgenabled = 'A') <> 8
        OR (SELECT count(*) FROM pg_trigger WHERE tgname IN ('inventory_read_audit_complete', 'inventory_read_receipt_complete',
            'mvp_read_receipt_complete', 'equipment_registration_command_complete') AND tgenabled = 'A'
            AND tgdeferrable AND tginitdeferred) <> 4
        OR (SELECT count(*) FROM mvp_pilot_migrations.history) <> 3
        OR EXISTS (SELECT 1 FROM maintenance."EquipmentRegistrationCommands")
        OR EXISTS (SELECT 1 FROM maintenance."InventoryReadAuditDetails")
        OR EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid IN ('mega_authorization_read_owner'::regrole,
            'mega_inventory_read_append_owner'::regrole, 'mega_inventory_read_facade_owner'::regrole,
            'mega_mvp_equipment_executor'::regrole))
        OR EXISTS (SELECT 1 FROM pg_roles r WHERE r.rolname IN ('mega_authorization_read_owner',
                'mega_inventory_read_append_owner', 'mega_inventory_read_facade_owner', 'mega_mvp_equipment_executor')
            AND (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls
                OR has_database_privilege(r.oid, current_database(), 'CREATE,TEMPORARY')
                OR has_parameter_privilege(r.oid, 'session_replication_role', 'SET,ALTER SYSTEM')))
        OR has_any_column_privilege('mega_app_runtime', 'maintenance."EquipmentRegistrationCommands"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_app_runtime', 'maintenance."PhysicalAssets"', 'INSERT,UPDATE')
        OR has_any_column_privilege('mega_mvp_equipment_executor', 'maintenance."EquipmentRegistrationCommands"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_mvp_equipment_executor', 'maintenance."PhysicalAssets"', 'INSERT,UPDATE') THEN
        RAISE EXCEPTION 'Pilot transition failed its trigger, ledger or effective privilege checks.' USING ERRCODE = '42501';
    END IF;
END;
$verify$;
COMMIT;
