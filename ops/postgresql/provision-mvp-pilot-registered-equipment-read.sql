-- Assign the one committed registration to the existing read-only customer using the operator's A2 session.
BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '15s';

DO $prepare$
DECLARE
    approved mvp_pilot_authority.approval%ROWTYPE;
    registration mvp_pilot_authority.equipment_registration%ROWTYPE;
    selected_asset uuid;
    operator_session uuid;
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR current_user<>'mega_pilot_admin' OR current_user<>session_user
        OR inet_server_addr() IS NOT NULL OR inet_client_addr() IS NOT NULL OR pg_is_in_recovery()
        OR current_setting('session_replication_role')<>'origin'
        OR (SELECT system_identifier FROM pg_control_system())<>7717653298606258208
        OR NOT EXISTS (SELECT 1 FROM mvp_pilot_migrations.history WHERE migration_id='pilot-d32-equipment-registration-v1') THEN
        RAISE EXCEPTION 'The approved pilot registration installation is required.' USING ERRCODE='42501';
    END IF;
    PERFORM pg_advisory_xact_lock(670218, 1);
    SELECT * INTO STRICT approved FROM mvp_pilot_authority.approval;
    SELECT * INTO STRICT registration FROM mvp_pilot_authority.equipment_registration;
    IF registration.operator_id<>approved.operator_id OR registration.read_asset_id IS NOT NULL
        OR NOT maintenance.authority_permission_live(approved.management_permission_id)
        OR NOT maintenance.authority_permission_live(approved.read_permission_id)
        OR NOT EXISTS (SELECT 1 FROM public."AspNetUsers" WHERE "Id"=approved.customer_id
            AND "UserName"='mvp-pilot-tester' AND "AccountKind"=2 AND "IsActive") THEN
        RAISE EXCEPTION 'The read approval is already used or its authority does not match.' USING ERRCODE='42501';
    END IF;
    SELECT c."AssetId" INTO STRICT selected_asset
    FROM maintenance."EquipmentRegistrationCommands" c
    JOIN maintenance."AssetInstallations" i ON i."Id"=c."InstallationId" AND i."AssetId"=c."AssetId"
    WHERE c."AccountId"=registration.registrar_id AND c."TerminalId"=registration.terminal_id
        AND c."LocationId"=registration.location_id AND c."CompletedAtUtc" IS NOT NULL
        AND i."TerminalId"=registration.terminal_id AND i."LocationId"=registration.location_id
        AND i."InstallationNumber"=1 AND i."ClosedRecordedAtUtc" IS NULL;
    SELECT "Id" INTO STRICT operator_session FROM public."UserSessions"
    WHERE "UserId"=approved.operator_id AND "RevokedAtUtc" IS NULL AND "IdleExpiresAtUtc">clock_timestamp()
        AND "AbsoluteExpiresAtUtc">clock_timestamp() ORDER BY "CreatedAtUtc" DESC LIMIT 1;
    PERFORM maintenance.record_audit_begin_actor(approved.operator_id,operator_session);
    UPDATE mvp_pilot_authority.equipment_registration
        SET read_asset_id=selected_asset, assigned_read_in=pg_current_xact_id()
        WHERE singleton;
END;
$prepare$;

SET LOCAL ROLE mega_record_audit_writer;
INSERT INTO maintenance."AccountPermissionGrants" ("Id","TerminalGrantId","OperationKey","ResourceSelectorKind",
    "ResourceKind","ResourceId","MayDelegate","AssignmentKind","SourcePermissionGrantId")
SELECT e.read_permission_id,a.customer_terminal_grant_id,'customer.inventory.read',2,4,e.read_asset_id,false,2,
    a.management_permission_id
FROM mvp_pilot_authority.equipment_registration e JOIN mvp_pilot_authority.approval a ON a.operator_id=e.operator_id
WHERE e.assigned_read_in=pg_current_xact_id();
RESET ROLE;

SET CONSTRAINTS ALL IMMEDIATE;
DO $verify$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM mvp_pilot_authority.equipment_registration e JOIN mvp_pilot_authority.approval a ON a.operator_id=e.operator_id
        JOIN maintenance."AccountPermissionGrants" p ON p."Id"=e.read_permission_id AND p."TerminalGrantId"=a.customer_terminal_grant_id
        WHERE p."OperationKey"='customer.inventory.read' AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=4
            AND p."ResourceId"=e.read_asset_id AND NOT p."MayDelegate" AND maintenance.authority_permission_live(p."Id")
    ) THEN
        RAISE EXCEPTION 'The single approved equipment read grant could not be verified.' USING ERRCODE='42501';
    END IF;
END;
$verify$;
COMMIT;
