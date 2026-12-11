-- Execute once on the offline, approved pilot after provisioning the synthetic A2 account
-- and starting a real A2 session for mvp-pilot-operator. This migration grants no runtime table writes.
BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '20s';

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin' OR current_user <> session_user
        OR inet_server_addr() IS NOT NULL OR inet_client_addr() IS NOT NULL OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR (SELECT array_agg(migration_id ORDER BY migration_id) FROM mvp_pilot_migrations.history)
            IS DISTINCT FROM ARRAY['pilot-c2a-authorization-lock-v1','pilot-c2b-inventory-audit-v1','pilot-d22-equipment-ledger-v1']
        OR to_regnamespace('mvp_equipment_registration') IS NOT NULL
        OR NOT EXISTS (SELECT 1 FROM pg_authid r WHERE rolname = 'mega_mvp_equipment_executor' AND rolpassword IS NULL
            AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls)
            AND NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE r.oid IN (m.roleid,m.member,m.grantor))
            AND NOT EXISTS (SELECT 1 FROM pg_shdepend d WHERE d.refclassid='pg_authid'::regclass AND d.refobjid=r.oid))
        OR NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid='maintenance.authority_write_guard()'::regprocedure
            AND NOT prosecdef AND proowner='mega_record_audit_writer'::regrole
            AND md5(btrim(regexp_replace(prosrc, '[[:space:]]+', ' ', 'g')))='6d50923e887de5d19ecbb36f6932852a') THEN
        RAISE EXCEPTION 'The isolated D.3.1 pilot and its known authority guard are required.' USING ERRCODE='42501';
    END IF;
END;
$target$;

CREATE TABLE mvp_pilot_authority.equipment_registration (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    operator_id uuid NOT NULL REFERENCES public."AspNetUsers" ("Id"),
    registrar_id uuid NOT NULL UNIQUE REFERENCES public."AspNetUsers" ("Id"),
    terminal_id uuid NOT NULL,
    location_id uuid NOT NULL,
    registrar_grant_id uuid NOT NULL UNIQUE,
    write_permission_id uuid NOT NULL UNIQUE,
    read_permission_id uuid NOT NULL UNIQUE,
    provisioned_in xid8 NOT NULL,
    read_asset_id uuid REFERENCES maintenance."PhysicalAssets" ("Id"),
    assigned_read_in xid8,
    FOREIGN KEY (terminal_id, location_id) REFERENCES maintenance."Locations" ("TerminalId", "Id"),
    CHECK (operator_id <> registrar_id AND num_nonnulls(read_asset_id, assigned_read_in) IN (0, 2))
);
REVOKE ALL ON mvp_pilot_authority.equipment_registration FROM PUBLIC;
GRANT SELECT ON mvp_pilot_authority.equipment_registration TO mega_record_audit_writer;

DO $approve$
DECLARE
    approved mvp_pilot_authority.approval%ROWTYPE;
    registrar uuid;
    operator_session uuid;
    location constant uuid := 'f4110000-0000-4000-8000-000000000a01';
BEGIN
    SELECT * INTO STRICT approved FROM mvp_pilot_authority.approval;
    SELECT "Id" INTO STRICT registrar FROM public."AspNetUsers"
        WHERE "UserName"='mvp-pilot-equipment-registrar' AND "AccountKind"=1 AND "IsActive";
    IF NOT EXISTS (SELECT 1 FROM public."AspNetUsers" WHERE "Id"=approved.operator_id
            AND "UserName"='mvp-pilot-operator' AND "AccountKind"=1 AND "IsActive")
        OR approved.terminal_id <> 'df77bea1-47c0-4991-8b89-b4d6b6b8da68'
        OR NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.filling_islands
            WHERE terminal_id=approved.terminal_id AND location_id=location)
        OR NOT EXISTS (SELECT 1 FROM maintenance."TerminalLocationHistoryHeads" h
            JOIN maintenance."LocationRevisions" r ON r."TerminalId"=h."TerminalId" AND r."TreeVersion"<=h."LastTreeVersion"
            WHERE h."TerminalId"=approved.terminal_id AND r."LocationId"=location)
        OR NOT maintenance.authority_permission_live(approved.management_permission_id)
        OR EXISTS (SELECT 1 FROM maintenance."AccountTerminalGrants" WHERE "AccountId"=registrar) THEN
        RAISE EXCEPTION 'The approved operator, registrar, or exact pilot location did not match.' USING ERRCODE='42501';
    END IF;
    SELECT "Id" INTO STRICT operator_session FROM public."UserSessions" WHERE "UserId"=approved.operator_id
        AND "RevokedAtUtc" IS NULL AND "IdleExpiresAtUtc">clock_timestamp() AND "AbsoluteExpiresAtUtc">clock_timestamp()
        ORDER BY "CreatedAtUtc" DESC LIMIT 1;
    PERFORM pg_advisory_xact_lock(670218, 1);
    PERFORM maintenance.record_audit_begin_actor(approved.operator_id,operator_session);
    INSERT INTO mvp_pilot_authority.equipment_registration
        (operator_id,registrar_id,terminal_id,location_id,registrar_grant_id,write_permission_id,read_permission_id,provisioned_in)
    VALUES (approved.operator_id,registrar,approved.terminal_id,location,gen_random_uuid(),gen_random_uuid(),
        gen_random_uuid(),pg_current_xact_id());
END;
$approve$;

-- Extend the pilot's approval checks only. The native C1-A source, account, association,
-- policy, resource and audit checks still run for both assignments.
DO $guard$
DECLARE
    definition text := pg_get_functiondef('maintenance.authority_write_guard()'::regprocedure);
    terminal_anchor constant text := 'AND (a.provisioning_transaction <> pg_current_xact_id() OR a.customer_terminal_grant_id <> NEW."Id"';
    permission_anchor constant text := 'AND (a.provisioning_transaction <> pg_current_xact_id() OR a.read_permission_id <> NEW."Id"';
    terminal_binding constant text := $binding$
        AND NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.equipment_registration e
            WHERE e.provisioned_in=pg_current_xact_id() AND e.operator_id=a.operator_id AND e.operator_id=proof."ActorAccountId"
                AND e.registrar_id=NEW."AccountId" AND e.registrar_grant_id=NEW."Id" AND e.terminal_id=NEW."TerminalId"
                AND NEW."OrganizationId"=a.organization_id AND NEW."AssociationId"=a.association_id
                AND NEW."AccountKind"=1 AND NEW."RoleCode"=5 AND NEW."ScopeKind"=2 AND NEW."AccessMode"=1
                AND NEW."SourceKind"=2 AND NEW."ValidUntilUtc" IS NULL)
    $binding$;
    permission_binding constant text := $binding$
        AND NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.equipment_registration e
            WHERE e.operator_id=a.operator_id AND e.operator_id=proof."ActorAccountId"
                AND NEW."AssignmentKind"=2 AND NEW."ResourceSelectorKind"=2 AND NOT NEW."MayDelegate"
                AND NEW."SourcePermissionGrantId"=a.management_permission_id
                AND NEW."DelegationAuthorityPermissionGrantId" IS NULL AND NEW."ValidUntilUtc" IS NULL
                AND (
                    e.provisioned_in=pg_current_xact_id() AND NEW."Id"=e.write_permission_id
                    AND NEW."TerminalGrantId"=e.registrar_grant_id AND NEW."OperationKey"='personnel.asset.create-and-install'
                    AND NEW."ResourceKind"=2 AND NEW."ResourceId"=e.location_id
                    OR
                    e.assigned_read_in=pg_current_xact_id() AND NEW."Id"=e.read_permission_id
                    AND NEW."TerminalGrantId"=a.customer_terminal_grant_id AND NEW."OperationKey"='customer.inventory.read'
                    AND NEW."ResourceKind"=4 AND NEW."ResourceId"=e.read_asset_id
                ))
    $binding$;
BEGIN
    IF length(definition)-length(replace(definition,terminal_anchor,''))<>length(terminal_anchor)
        OR length(definition)-length(replace(definition,permission_anchor,''))<>length(permission_anchor) THEN
        RAISE EXCEPTION 'Expected exactly two established pilot approval anchors.' USING ERRCODE='42501';
    END IF;
    EXECUTE replace(replace(definition,terminal_anchor,terminal_binding||terminal_anchor),
        permission_anchor,permission_binding||permission_anchor);
END;
$guard$;

SET LOCAL ROLE mega_record_audit_writer;
INSERT INTO maintenance."AccountTerminalGrants" ("Id","AccountId","AccountKind","RoleCode","ScopeKind","TerminalId",
    "OrganizationId","AssociationId","AccessMode","SourceKind","AuthoritySourcePermissionGrantId")
SELECT e.registrar_grant_id,e.registrar_id,1,5,2,e.terminal_id,a.organization_id,a.association_id,1,2,a.management_permission_id
FROM mvp_pilot_authority.equipment_registration e JOIN mvp_pilot_authority.approval a ON a.operator_id=e.operator_id;
INSERT INTO maintenance."AccountPermissionGrants" ("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","ResourceKind",
    "ResourceId","MayDelegate","AssignmentKind","SourcePermissionGrantId")
SELECT e.write_permission_id,e.registrar_grant_id,'personnel.asset.create-and-install',2,2,e.location_id,false,2,a.management_permission_id
FROM mvp_pilot_authority.equipment_registration e JOIN mvp_pilot_authority.approval a ON a.operator_id=e.operator_id;
RESET ROLE;

CREATE SCHEMA mvp_equipment_registration;
REVOKE ALL ON SCHEMA mvp_equipment_registration FROM PUBLIC;
GRANT USAGE ON SCHEMA maintenance,mvp_pilot_authority,mvp_equipment_registration TO mega_mvp_equipment_executor;
GRANT SELECT (registrar_id,terminal_id,location_id,registrar_grant_id,write_permission_id)
    ON mvp_pilot_authority.equipment_registration TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","AccountId","TerminalId","AccountKind","RoleCode","AccessMode")
    ON maintenance."AccountTerminalGrants" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","TerminalGrantId","OperationKey","ResourceSelectorKind","ResourceKind","ResourceId","MayDelegate")
    ON maintenance."AccountPermissionGrants" TO mega_mvp_equipment_executor;
GRANT SELECT ("TerminalId","LastTreeVersion") ON maintenance."TerminalLocationHistoryHeads" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","DisplayName","Manufacturer","Model","SerialNumber","SerialNumberPresence"),
    INSERT ("Id","DisplayName","Manufacturer","Model","SerialNumber","SerialNumberPresence","CreatedAtUtc")
    ON maintenance."PhysicalAssets" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","AssetId","TerminalId","LocationId","InstallationNumber","ClosedRecordedAtUtc")
    ON maintenance."AssetInstallations" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","EventKind","ActorAccountId","DatabaseTransactionId","CorrelationId","RelatedResponsibilityId",
    "TargetKind","TargetAssetId","TargetInstallationId","ScopeTerminalId")
    ON maintenance."AuditEvents" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","CreationAuditEventId","OriginKind","CreatedByAccountId","TargetKind","TargetAssetId",
    "TargetInstallationId","WorkTerminalId") ON maintenance."RecordResponsibilities" TO mega_mvp_equipment_executor;
GRANT SELECT ("CommandId","AccountId","KeyDigest","TerminalId","LocationId","CanonicalPayloadDigest","DatabaseTransactionId",
    "CorrelationId","ActorAuditId","AssetId","InstallationId","CompletedAtUtc"),
    INSERT ("AccountId","KeyContractVersion","KeyDigest","OperationIdentifier","TerminalId","LocationId",
        "CanonicalPayloadVersion","CanonicalPayloadDigest","OriginalSessionId","CorrelationId","ActorAuditId"),
    UPDATE ("AssetId","InstallationId") ON maintenance."EquipmentRegistrationCommands" TO mega_mvp_equipment_executor;
GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid), maintenance.record_audit_assert_actor(),
    maintenance.authority_permission_live(uuid), maintenance.asset_installation_open(uuid,uuid,uuid,uuid,bigint,bigint)
    TO mega_mvp_equipment_executor;

CREATE FUNCTION mvp_equipment_registration.register(
    p_account uuid, p_session uuid, p_terminal uuid, p_location uuid, p_key bytea, p_payload bytea,
    p_asset uuid, p_name text, p_manufacturer text, p_model text, p_serial text, p_serial_presence smallint
) RETURNS TABLE(created boolean, registered_asset_id uuid, registered_installation_id uuid)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $register$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    command_id uuid;
    existing_main record;
    opened_id uuid;
    tree_version bigint;
    grant_id uuid;
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR session_user<>'mega_app_runtime'
        OR current_setting('transaction_isolation')<>'read committed' THEN
        RAISE EXCEPTION 'Restricted pilot runtime and READ COMMITTED required.' USING ERRCODE='42501';
    END IF;
    IF octet_length(p_key) IS DISTINCT FROM 32 OR octet_length(p_payload) IS DISTINCT FROM 32 OR p_asset IS NULL
        OR p_name IS NULL OR octet_length(p_name)+coalesce(octet_length(p_manufacturer),0)
            +coalesce(octet_length(p_model),0)+coalesce(octet_length(p_serial),0)>4096 THEN
        RAISE EXCEPTION 'Invalid equipment command contract.' USING ERRCODE='22023';
    END IF;

    -- Same lock as the pilot read facade and the guarded source mutations.
    PERFORM pg_advisory_xact_lock(670218, 1);
    PERFORM maintenance.record_audit_begin_actor(p_account,p_session);
    proof:=maintenance.record_audit_assert_actor();
    SELECT g."Id" INTO grant_id
    FROM mvp_pilot_authority.equipment_registration e
    JOIN maintenance."AccountTerminalGrants" g ON g."Id"=e.registrar_grant_id
    JOIN maintenance."AccountPermissionGrants" p ON p."Id"=e.write_permission_id AND p."TerminalGrantId"=g."Id"
    WHERE e.registrar_id=proof."ActorAccountId" AND e.terminal_id=p_terminal AND e.location_id=p_location
        AND g."AccountId"=proof."ActorAccountId" AND g."TerminalId"=p_terminal AND g."AccountKind"=1
        AND g."RoleCode"=5 AND g."AccessMode"=1 AND p."OperationKey"='personnel.asset.create-and-install'
        AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=2 AND p."ResourceId"=p_location AND NOT p."MayDelegate"
        AND maintenance.authority_permission_live(p."Id");
    IF grant_id IS NULL THEN
        RETURN;
    END IF;

    INSERT INTO maintenance."EquipmentRegistrationCommands" ("AccountId","KeyContractVersion","KeyDigest","OperationIdentifier",
        "TerminalId","LocationId","CanonicalPayloadVersion","CanonicalPayloadDigest","OriginalSessionId","CorrelationId","ActorAuditId")
    VALUES (proof."ActorAccountId",1,p_key,'personnel.asset.create-and-install',p_terminal,p_location,1,p_payload,p_session,
        proof."CorrelationId",proof."Id")
    ON CONFLICT ("AccountId","KeyDigest") DO NOTHING RETURNING "CommandId" INTO command_id;

    IF command_id IS NULL THEN
        -- A fresh statement observes only a committed reservation, after current authorization.
        SELECT c."AssetId",c."InstallationId",c."CanonicalPayloadDigest",c."TerminalId",c."LocationId",
            a."DisplayName",a."Manufacturer",a."Model",a."SerialNumber",a."SerialNumberPresence"
        INTO STRICT existing_main
        FROM maintenance."EquipmentRegistrationCommands" c JOIN maintenance."PhysicalAssets" a ON a."Id"=c."AssetId"
        WHERE c."AccountId"=proof."ActorAccountId" AND c."KeyDigest"=p_key AND c."CompletedAtUtc" IS NOT NULL;
        IF ROW(existing_main."TerminalId",existing_main."LocationId",existing_main."CanonicalPayloadDigest",
            existing_main."DisplayName",existing_main."Manufacturer",existing_main."Model",existing_main."SerialNumber",
            existing_main."SerialNumberPresence")
            IS DISTINCT FROM ROW(p_terminal,p_location,p_payload,p_name,p_manufacturer,p_model,p_serial,p_serial_presence) THEN
            RAISE EXCEPTION 'Equipment command key is bound to different content.'
                USING ERRCODE='23505', CONSTRAINT='pilot_equipment_idempotency_conflict';
        END IF;
        RETURN QUERY SELECT false,existing_main."AssetId",existing_main."InstallationId";
        RETURN;
    END IF;

    SELECT "LastTreeVersion" INTO STRICT tree_version FROM maintenance."TerminalLocationHistoryHeads"
        WHERE "TerminalId"=p_terminal;
    INSERT INTO maintenance."PhysicalAssets" ("Id","DisplayName","Manufacturer","Model","SerialNumber","SerialNumberPresence","CreatedAtUtc")
    VALUES (p_asset,p_name,p_manufacturer,p_model,p_serial,p_serial_presence,clock_timestamp());
    SELECT "Id" INTO STRICT opened_id FROM maintenance.asset_installation_open(p_asset,p_terminal,p_location,NULL,tree_version,NULL);
    UPDATE maintenance."EquipmentRegistrationCommands" c SET "AssetId"=p_asset,"InstallationId"=opened_id
        WHERE c."CommandId"=command_id AND c."DatabaseTransactionId"=pg_current_xact_id();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'The current reservation could not be completed.' USING ERRCODE='23514';
    END IF;
    PERFORM maintenance.record_audit_assert_actor();
    SET CONSTRAINTS ALL IMMEDIATE;
    RETURN QUERY SELECT true,p_asset,opened_id;
END;
$register$;

REVOKE ALL ON FUNCTION mvp_equipment_registration.register(uuid,uuid,uuid,uuid,bytea,bytea,uuid,text,text,text,text,smallint) FROM PUBLIC;
ALTER FUNCTION mvp_equipment_registration.register(uuid,uuid,uuid,uuid,bytea,bytea,uuid,text,text,text,text,smallint)
    OWNER TO mega_mvp_equipment_executor;
GRANT USAGE ON SCHEMA mvp_equipment_registration TO mega_app_runtime;
GRANT EXECUTE ON FUNCTION mvp_equipment_registration.register(uuid,uuid,uuid,uuid,bytea,bytea,uuid,text,text,text,text,smallint)
    TO mega_app_runtime;
SET CONSTRAINTS ALL IMMEDIATE;
DO $verify$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.equipment_registration e WHERE maintenance.authority_permission_live(e.write_permission_id))
        OR pg_has_role('mega_app_runtime','mega_mvp_equipment_executor','MEMBER')
        OR has_any_column_privilege('mega_app_runtime','maintenance."PhysicalAssets"','INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_app_runtime','maintenance."EquipmentRegistrationCommands"','SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_mvp_equipment_executor','maintenance."AssetInstallations"','INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_mvp_equipment_executor','maintenance."AccountPermissionGrants"','INSERT,UPDATE,REFERENCES') THEN
        RAISE EXCEPTION 'Unexpected pilot registration scope or privileges.' USING ERRCODE='42501';
    END IF;
END;
$verify$;
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-d32-equipment-registration-v1');
COMMIT;
