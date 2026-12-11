-- D.2.2 ledger DDL for the separate pilot migration chain. Included by the guarded installer only.
CREATE TABLE maintenance."EquipmentRegistrationCommands" (
    "CommandId" uuid NOT NULL DEFAULT (pg_catalog.gen_random_uuid()),
    "AccountId" uuid NOT NULL,
    "KeyContractVersion" smallint NOT NULL,
    "KeyDigest" bytea NOT NULL,
    "OperationIdentifier" character varying(128) COLLATE "C" NOT NULL,
    "TerminalId" uuid NOT NULL,
    "LocationId" uuid NOT NULL,
    "CanonicalPayloadVersion" smallint NOT NULL,
    "CanonicalPayloadDigest" bytea NOT NULL,
    "OriginalSessionId" uuid NOT NULL,
    "DatabaseTransactionId" xid8 NOT NULL DEFAULT (pg_catalog.pg_current_xact_id()),
    "CorrelationId" uuid NOT NULL,
    "ActorAuditId" uuid NOT NULL,
    "AssetId" uuid,
    "InstallationId" uuid,
    "CreatedAtUtc" timestamp(6) with time zone NOT NULL DEFAULT (pg_catalog.clock_timestamp()),
    "CompletedAtUtc" timestamp(6) with time zone,
    CONSTRAINT "PK_EquipmentRegistrationCommands" PRIMARY KEY ("CommandId"),
    CONSTRAINT "AK_EquipmentRegistrationCommands_AccountId_KeyDigest" UNIQUE ("AccountId", "KeyDigest"),
    CONSTRAINT "CK_EquipmentCommands_Completion" CHECK (num_nonnulls("AssetId", "InstallationId", "CompletedAtUtc") IN (0, 3)),
    CONSTRAINT "CK_EquipmentCommands_Digests" CHECK (octet_length("KeyDigest") = 32 AND octet_length("CanonicalPayloadDigest") = 32),
    CONSTRAINT "CK_EquipmentCommands_Identity" CHECK ('00000000-0000-0000-0000-000000000000'::uuid NOT IN
    ("CommandId", "AccountId", "TerminalId", "LocationId", "OriginalSessionId", "CorrelationId", "ActorAuditId")),
    CONSTRAINT "CK_EquipmentCommands_Operation" CHECK ("OperationIdentifier" = 'personnel.asset.create-and-install'),
    CONSTRAINT "CK_EquipmentCommands_Time" CHECK (isfinite("CreatedAtUtc") AND ("CompletedAtUtc" IS NULL
    OR (isfinite("CompletedAtUtc") AND "CompletedAtUtc" >= "CreatedAtUtc"))),
    CONSTRAINT "CK_EquipmentCommands_Versions" CHECK ("KeyContractVersion" = 1 AND "CanonicalPayloadVersion" = 1),
    CONSTRAINT "FK_EquipmentRegistrationCommands_AssetInstallations_Installati~" FOREIGN KEY ("InstallationId") REFERENCES maintenance."AssetInstallations" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_EquipmentRegistrationCommands_Locations_TerminalId_Location~" FOREIGN KEY ("TerminalId", "LocationId") REFERENCES maintenance."Locations" ("TerminalId", "Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_EquipmentRegistrationCommands_PhysicalAssets_AssetId" FOREIGN KEY ("AssetId") REFERENCES maintenance."PhysicalAssets" ("Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_EquipmentRegistrationCommands_AssetId" ON maintenance."EquipmentRegistrationCommands" ("AssetId");

CREATE UNIQUE INDEX "IX_EquipmentRegistrationCommands_DatabaseTransactionId" ON maintenance."EquipmentRegistrationCommands" ("DatabaseTransactionId");

CREATE INDEX "IX_EquipmentRegistrationCommands_InstallationId" ON maintenance."EquipmentRegistrationCommands" ("InstallationId");

CREATE INDEX "IX_EquipmentRegistrationCommands_TerminalId_LocationId" ON maintenance."EquipmentRegistrationCommands" ("TerminalId", "LocationId");

CREATE FUNCTION maintenance.equipment_registration_command_write_guard() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $guard$
BEGIN
    IF TG_OP IN ('DELETE', 'TRUNCATE') THEN
        RAISE EXCEPTION 'Equipment registration commands cannot be removed.'
            USING ERRCODE = '23514', CONSTRAINT = 'equipment_registration_command_immutable';
    END IF;

    IF TG_OP = 'INSERT' THEN
        IF NEW."DatabaseTransactionId" IS DISTINCT FROM pg_current_xact_id()
            OR num_nonnulls(NEW."AssetId", NEW."InstallationId", NEW."CompletedAtUtc") <> 0 THEN
            RAISE EXCEPTION 'An equipment command must start as a reservation in the current transaction.'
                USING ERRCODE = '23514', CONSTRAINT = 'equipment_registration_command_reservation';
        END IF;
        NEW."CreatedAtUtc" := clock_timestamp();
        RETURN NEW;
    END IF;

    IF OLD."CompletedAtUtc" IS NOT NULL
        OR OLD."DatabaseTransactionId" IS DISTINCT FROM pg_current_xact_id()
        OR ROW(NEW."CommandId", NEW."AccountId", NEW."KeyContractVersion", NEW."KeyDigest",
            NEW."OperationIdentifier", NEW."TerminalId", NEW."LocationId", NEW."CanonicalPayloadVersion",
            NEW."CanonicalPayloadDigest", NEW."OriginalSessionId", NEW."DatabaseTransactionId",
            NEW."CorrelationId", NEW."ActorAuditId", NEW."CreatedAtUtc", NEW."CompletedAtUtc")
        IS DISTINCT FROM
            ROW(OLD."CommandId", OLD."AccountId", OLD."KeyContractVersion", OLD."KeyDigest",
            OLD."OperationIdentifier", OLD."TerminalId", OLD."LocationId", OLD."CanonicalPayloadVersion",
            OLD."CanonicalPayloadDigest", OLD."OriginalSessionId", OLD."DatabaseTransactionId",
            OLD."CorrelationId", OLD."ActorAuditId", OLD."CreatedAtUtc", OLD."CompletedAtUtc") THEN
        RAISE EXCEPTION 'Equipment command identity and completed results are immutable.'
            USING ERRCODE = '23514', CONSTRAINT = 'equipment_registration_command_immutable';
    END IF;
    NEW."CompletedAtUtc" := clock_timestamp();
    RETURN NEW;
END;
$guard$;

CREATE FUNCTION maintenance.equipment_registration_command_require_complete() RETURNS trigger
LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $complete$
BEGIN
    -- The deferred event carries the reservation. Check the final row and its append-only B2.7 evidence.
    -- ActorValidated has no SessionId. OriginalSessionId remains a reference for future trusted proof.
    IF NOT EXISTS (
        SELECT 1
        FROM maintenance."EquipmentRegistrationCommands" command
        JOIN maintenance."AuditEvents" actor
            ON actor."Id" = command."ActorAuditId"
            AND actor."EventKind" = 1
            AND actor."ActorAccountId" = command."AccountId"
            AND actor."DatabaseTransactionId" = command."DatabaseTransactionId"
            AND actor."CorrelationId" = command."CorrelationId"
        JOIN maintenance."AssetInstallations" installation
            ON installation."Id" = command."InstallationId"
            AND installation."AssetId" = command."AssetId"
            AND installation."TerminalId" = command."TerminalId"
            AND installation."LocationId" = command."LocationId"
            AND installation."InstallationNumber" = 1
            AND installation."ClosedRecordedAtUtc" IS NULL
        WHERE command."CommandId" = NEW."CommandId"
            AND command."DatabaseTransactionId" = pg_current_xact_id()
            AND command."CompletedAtUtc" IS NOT NULL
            AND NOT EXISTS (
                SELECT 1
                FROM (VALUES
                    (7, command."AssetId", NULL::uuid, NULL::uuid),
                    (8, NULL::uuid, command."InstallationId", command."TerminalId")
                ) target(kind, asset_id, installation_id, terminal_id)
                WHERE NOT EXISTS (
                    SELECT 1
                    FROM maintenance."RecordResponsibilities" responsibility
                    JOIN maintenance."AuditEvents" creation
                        ON creation."Id" = responsibility."CreationAuditEventId"
                        AND creation."EventKind" = 3
                    JOIN maintenance."AuditEvents" mutation
                        ON mutation."RelatedResponsibilityId" = responsibility."Id"
                        AND mutation."EventKind" = 2
                    WHERE responsibility."OriginKind" = 2
                        AND responsibility."CreatedByAccountId" = command."AccountId"
                        AND ROW(responsibility."TargetKind", responsibility."TargetAssetId",
                            responsibility."TargetInstallationId", responsibility."WorkTerminalId")
                            IS NOT DISTINCT FROM ROW(target.kind, target.asset_id, target.installation_id, target.terminal_id)
                        AND creation."RelatedResponsibilityId" = responsibility."Id"
                        AND ROW(creation."TargetKind", creation."TargetAssetId",
                            creation."TargetInstallationId", creation."ScopeTerminalId")
                            IS NOT DISTINCT FROM ROW(target.kind, target.asset_id, target.installation_id, target.terminal_id)
                        AND ROW(mutation."TargetKind", mutation."TargetAssetId",
                            mutation."TargetInstallationId", mutation."ScopeTerminalId")
                            IS NOT DISTINCT FROM ROW(target.kind, target.asset_id, target.installation_id, target.terminal_id)
                        AND creation."DatabaseTransactionId" = command."DatabaseTransactionId"
                        AND mutation."DatabaseTransactionId" = command."DatabaseTransactionId"
                        AND creation."CorrelationId" = command."CorrelationId"
                        AND mutation."CorrelationId" = command."CorrelationId"
                        AND creation."ActorAccountId" = command."AccountId"
                        AND mutation."ActorAccountId" = command."AccountId"
                )
            )
    ) THEN
        RAISE EXCEPTION 'An equipment command must complete with its exact transaction evidence.'
            USING ERRCODE = '23514', CONSTRAINT = 'equipment_registration_command_complete';
    END IF;
    RETURN NULL;
END;
$complete$;

-- SET CONSTRAINTS can consume the deferred check while the installation is still open.
-- Check subsequent closes against the indexed transaction identity without granting ledger access to the writer.
CREATE FUNCTION maintenance.equipment_registration_command_guard_installation_close() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $close$
BEGIN
    IF TG_RELID <> 'maintenance."AssetInstallations"'::regclass
        OR TG_LEVEL <> 'ROW' OR TG_OP <> 'UPDATE' THEN
        RAISE EXCEPTION 'Unexpected equipment registration installation trigger context.'
            USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1 FROM maintenance."EquipmentRegistrationCommands" command
        WHERE command."DatabaseTransactionId" = pg_current_xact_id()
            AND command."InstallationId" = NEW."Id"
    ) THEN
        RAISE EXCEPTION 'An equipment command must commit with its initial installation open.'
            USING ERRCODE = '23514', CONSTRAINT = 'equipment_registration_command_complete';
    END IF;
    RETURN NULL;
END;
$close$;

REVOKE ALL ON FUNCTION maintenance.equipment_registration_command_write_guard(),
    maintenance.equipment_registration_command_require_complete(),
    maintenance.equipment_registration_command_guard_installation_close() FROM PUBLIC;

CREATE TRIGGER equipment_registration_command_write
    BEFORE INSERT OR UPDATE OR DELETE ON maintenance."EquipmentRegistrationCommands"
    FOR EACH ROW EXECUTE FUNCTION maintenance.equipment_registration_command_write_guard();
CREATE TRIGGER equipment_registration_command_no_truncate
    BEFORE TRUNCATE ON maintenance."EquipmentRegistrationCommands"
    FOR EACH STATEMENT EXECUTE FUNCTION maintenance.equipment_registration_command_write_guard();
CREATE CONSTRAINT TRIGGER equipment_registration_command_complete
    AFTER INSERT ON maintenance."EquipmentRegistrationCommands"
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION maintenance.equipment_registration_command_require_complete();
CREATE TRIGGER equipment_registration_command_installation_close
    AFTER UPDATE ON maintenance."AssetInstallations"
    FOR EACH ROW WHEN (OLD."ClosedRecordedAtUtc" IS NULL AND NEW."ClosedRecordedAtUtc" IS NOT NULL)
    EXECUTE FUNCTION maintenance.equipment_registration_command_guard_installation_close();
ALTER TABLE maintenance."EquipmentRegistrationCommands"
    ENABLE ALWAYS TRIGGER equipment_registration_command_write;
ALTER TABLE maintenance."EquipmentRegistrationCommands"
    ENABLE ALWAYS TRIGGER equipment_registration_command_no_truncate;
ALTER TABLE maintenance."EquipmentRegistrationCommands"
    ENABLE ALWAYS TRIGGER equipment_registration_command_complete;
ALTER TABLE maintenance."AssetInstallations"
    ENABLE ALWAYS TRIGGER equipment_registration_command_installation_close;

-- Fail closed on default ACLs. Never transfer ownership or provision a command executor here.
DO $acl$
DECLARE
    ledger regclass := 'maintenance."EquipmentRegistrationCommands"'::regclass;
    guard regprocedure := 'maintenance.equipment_registration_command_write_guard()'::regprocedure;
    completion regprocedure := 'maintenance.equipment_registration_command_require_complete()'::regprocedure;
    installation_close regprocedure := 'maintenance.equipment_registration_command_guard_installation_close()'::regprocedure;
BEGIN
    IF EXISTS (
        SELECT 1 FROM pg_class relation
        CROSS JOIN LATERAL aclexplode(COALESCE(relation.relacl, acldefault('r', relation.relowner))) acl
        WHERE relation.oid = ledger AND acl.grantee <> relation.relowner
    ) OR EXISTS (
        SELECT 1 FROM pg_proc routine
        CROSS JOIN LATERAL aclexplode(COALESCE(routine.proacl, acldefault('f', routine.proowner))) acl
        WHERE routine.oid IN (guard, completion, installation_close) AND acl.grantee <> routine.proowner
    ) OR EXISTS (
        SELECT 1 FROM pg_roles principal
        WHERE principal.rolname IN ('mega_app_runtime', 'mega_record_audit_runtime', 'mega_history_runtime',
            'mega_record_audit_writer', 'mega_asset_installation_writer', 'mega_location_history_writer',
            'mega_authorization_read_owner', 'mega_inventory_read_append_owner', 'mega_inventory_read_facade_owner')
            AND (pg_has_role(principal.oid, current_user::regrole, 'MEMBER')
                OR has_table_privilege(principal.oid, ledger, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                OR has_any_column_privilege(principal.oid, ledger, 'SELECT,INSERT,UPDATE,REFERENCES')
                OR has_function_privilege(principal.oid, guard, 'EXECUTE')
                OR has_function_privilege(principal.oid, completion, 'EXECUTE')
                OR has_function_privilege(principal.oid, installation_close, 'EXECUTE'))
    ) THEN
        RAISE EXCEPTION 'Unexpected equipment command ledger privileges; operator review required.'
            USING ERRCODE = '42501';
    END IF;
END;
$acl$;
