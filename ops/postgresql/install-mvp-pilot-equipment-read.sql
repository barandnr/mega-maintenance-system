-- Add the audited read-only equipment projection to the approved local pilot.
BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin'
        OR session_user <> current_user OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR to_regclass('mvp_pilot_authority.filling_islands') IS NULL
        OR to_regprocedure('mvp_terminal_read.read_filling_islands(uuid,uuid,uuid,uuid)') IS NULL THEN
        RAISE EXCEPTION 'The approved isolated pilot with terminal and location read support is required.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

CREATE TABLE IF NOT EXISTS mvp_terminal_read.equipment_receipts (
    event_id uuid PRIMARY KEY REFERENCES mvp_terminal_read.receipts (event_id),
    scope_location_id uuid REFERENCES maintenance."Locations" ("Id"),
    requested_asset_id uuid,
    asset_ids uuid[] NOT NULL,
    result_count integer GENERATED ALWAYS AS (cardinality(asset_ids)) STORED,
    CHECK (cardinality(asset_ids) <= 500 AND array_position(asset_ids, NULL) IS NULL),
    CHECK (requested_asset_id IS NULL OR asset_ids = ARRAY[requested_asset_id])
);
REVOKE ALL ON mvp_terminal_read.equipment_receipts FROM PUBLIC;
GRANT INSERT (event_id, scope_location_id, requested_asset_id, asset_ids)
    ON mvp_terminal_read.equipment_receipts TO mega_mvp_terminal_reader;
CREATE OR REPLACE TRIGGER mvp_equipment_receipt_append_only
BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_terminal_read.equipment_receipts
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.reject_receipt_mutation();
ALTER TABLE mvp_terminal_read.equipment_receipts ENABLE ALWAYS TRIGGER mvp_equipment_receipt_append_only;

CREATE OR REPLACE TRIGGER mvp_equipment_installation_read_lock
BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON maintenance."AssetInstallations"
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.lock_source_change();
ALTER TABLE maintenance."AssetInstallations" ENABLE ALWAYS TRIGGER mvp_equipment_installation_read_lock;
CREATE OR REPLACE TRIGGER mvp_equipment_asset_read_lock
BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON maintenance."PhysicalAssets"
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.lock_source_change();
ALTER TABLE maintenance."PhysicalAssets" ENABLE ALWAYS TRIGGER mvp_equipment_asset_read_lock;

GRANT SELECT ("Id", "DisplayName", "Manufacturer", "Model", "SerialNumber")
    ON maintenance."PhysicalAssets" TO mega_mvp_terminal_reader;
GRANT SELECT ("AssetId", "TerminalId", "LocationId", "ClosedRecordedAtUtc")
    ON maintenance."AssetInstallations" TO mega_mvp_terminal_reader;

CREATE OR REPLACE FUNCTION mvp_terminal_read.read_equipment(
    account_id uuid, session_id uuid, terminal_id uuid, island_id uuid, asset_id uuid
) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $read$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    allowed_terminal record;
    island jsonb;
    equipment jsonb;
    asset_ids uuid[];
    receipt_id uuid := gen_random_uuid();
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR session_user <> 'mega_app_runtime'
        OR current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Pilot runtime and READ COMMITTED are required.' USING ERRCODE = '42501';
    END IF;
    PERFORM pg_advisory_xact_lock_shared(670218, 1);
    PERFORM maintenance.record_audit_begin_actor(account_id, session_id);
    proof := maintenance.record_audit_assert_actor();

    SELECT DISTINCT t."Id", t."DisplayName", g."OrganizationId" INTO allowed_terminal
    FROM maintenance."AccountTerminalGrants" g
    JOIN maintenance."AccountPermissionGrants" p ON p."TerminalGrantId" = g."Id"
    JOIN maintenance."Terminals" t ON t."Id" = g."TerminalId"
    WHERE t."Id" = read_equipment.terminal_id AND g."AccountId" = proof."ActorAccountId"
        AND g."AccountKind" = 2 AND g."ScopeKind" = 2 AND g."RoleCode" IN (1, 2) AND g."AccessMode" = 1
        AND p."OperationKey" = 'customer.inventory.read' AND p."ResourceSelectorKind" = 2
        AND p."ResourceKind" = 1 AND p."ResourceId" = t."Id" AND maintenance.authority_permission_live(p."Id");
    IF NOT FOUND THEN
        RETURN NULL;
    END IF;

    IF read_equipment.island_id IS NOT NULL THEN
        SELECT jsonb_build_object('id', l."Id", 'displayName', l."DisplayName") INTO island
        FROM mvp_pilot_authority.filling_islands registered
        JOIN maintenance."Locations" l ON l."Id" = registered.location_id AND l."TerminalId" = registered.terminal_id
        WHERE l."TerminalId" = allowed_terminal."Id" AND l."Id" = read_equipment.island_id
            AND EXISTS (
                SELECT 1 FROM maintenance."AccountPermissionGrants" p
                JOIN maintenance."AccountTerminalGrants" g ON g."Id" = p."TerminalGrantId"
                WHERE g."AccountId" = proof."ActorAccountId" AND g."TerminalId" = allowed_terminal."Id"
                    AND g."OrganizationId" = allowed_terminal."OrganizationId" AND g."AccessMode" = 1
                    AND p."OperationKey" = 'customer.inventory.read' AND p."ResourceSelectorKind" = 2
                    AND p."ResourceKind" = 2 AND p."ResourceId" = l."Id"
                    AND maintenance.authority_permission_live(p."Id")
            );
        IF NOT FOUND THEN
            RETURN NULL;
        END IF;
    END IF;

    WITH eligible AS (
        SELECT a."Id", a."DisplayName", a."Manufacturer", a."Model", a."SerialNumber",
               l."Id" AS location_id, l."DisplayName" AS location_name,
               registered.location_id IS NOT NULL AS filling_island
        FROM maintenance."AssetInstallations" i
        JOIN maintenance."PhysicalAssets" a ON a."Id" = i."AssetId"
        JOIN maintenance."Locations" l ON l."Id" = i."LocationId" AND l."TerminalId" = i."TerminalId"
        LEFT JOIN mvp_pilot_authority.filling_islands registered
          ON registered.location_id = l."Id" AND registered.terminal_id = l."TerminalId"
        WHERE i."TerminalId" = allowed_terminal."Id" AND i."ClosedRecordedAtUtc" IS NULL
            AND (read_equipment.island_id IS NULL OR i."LocationId" = read_equipment.island_id)
            AND (read_equipment.asset_id IS NULL OR a."Id" = read_equipment.asset_id)
            AND EXISTS (
                SELECT 1 FROM maintenance."AccountTerminalGrants" g
                JOIN maintenance."AccountPermissionGrants" asset ON asset."TerminalGrantId" = g."Id"
                JOIN maintenance."AccountPermissionGrants" location ON location."TerminalGrantId" = g."Id"
                WHERE g."AccountId" = proof."ActorAccountId" AND g."TerminalId" = i."TerminalId"
                    AND g."OrganizationId" = allowed_terminal."OrganizationId"
                    AND g."AccountKind" = 2 AND g."ScopeKind" = 2 AND g."RoleCode" IN (1, 2) AND g."AccessMode" = 1
                    AND asset."OperationKey" = 'customer.inventory.read' AND asset."ResourceSelectorKind" = 2
                    AND asset."ResourceKind" = 4 AND asset."ResourceId" = a."Id"
                    AND location."OperationKey" = 'customer.inventory.read' AND location."ResourceSelectorKind" = 2
                    AND location."ResourceKind" = 2 AND location."ResourceId" = l."Id"
                    AND maintenance.authority_permission_live(asset."Id")
                    AND maintenance.authority_permission_live(location."Id")
            )
        ORDER BY a."DisplayName", a."Id" LIMIT 501
    )
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', "Id", 'displayName', "DisplayName", 'manufacturer', "Manufacturer", 'model', "Model",
               'serialNumber', "SerialNumber", 'location', jsonb_build_object(
                   'id', location_id, 'displayName', location_name, 'isFillingIsland', filling_island)
           ) ORDER BY "DisplayName", "Id"), '[]'::jsonb),
           coalesce(array_agg("Id" ORDER BY "DisplayName", "Id"), ARRAY[]::uuid[])
    INTO equipment, asset_ids FROM eligible;
    IF read_equipment.asset_id IS NOT NULL AND cardinality(asset_ids) <> 1 THEN
        RETURN NULL;
    END IF;

    INSERT INTO mvp_terminal_read.receipts (
        event_id, actor_event_id, actor_id, transaction_id, correlation_id, operation, scope_organization_id, terminal_ids
    ) VALUES (
        receipt_id, proof."Id", proof."ActorAccountId", pg_current_xact_id(), gen_random_uuid(),
        'customer.inventory.read', allowed_terminal."OrganizationId", ARRAY[allowed_terminal."Id"]
    );
    INSERT INTO mvp_terminal_read.equipment_receipts (event_id, scope_location_id, requested_asset_id, asset_ids)
    VALUES (receipt_id, read_equipment.island_id, read_equipment.asset_id, asset_ids);
    PERFORM mvp_terminal_read.append_read(receipt_id);
    RETURN jsonb_build_object('terminal', jsonb_build_object('id', allowed_terminal."Id", 'displayName', allowed_terminal."DisplayName"),
                              'island', island, 'equipment', equipment);
END;
$read$;
ALTER FUNCTION mvp_terminal_read.read_equipment(uuid, uuid, uuid, uuid, uuid) OWNER TO mega_mvp_terminal_reader;
REVOKE ALL ON FUNCTION mvp_terminal_read.read_equipment(uuid, uuid, uuid, uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mvp_terminal_read.read_equipment(uuid, uuid, uuid, uuid, uuid) TO mega_app_runtime;

DO $privileges$
BEGIN
    IF has_any_column_privilege('mega_app_runtime', 'maintenance."PhysicalAssets"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_app_runtime', 'maintenance."AssetInstallations"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_any_column_privilege('mega_app_runtime', 'mvp_terminal_read.equipment_receipts', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR pg_has_role('mega_app_runtime', 'mega_mvp_terminal_reader', 'MEMBER') THEN
        RAISE EXCEPTION 'The runtime may only execute the audited equipment reader.' USING ERRCODE = '42501';
    END IF;
END;
$privileges$;
COMMIT;
