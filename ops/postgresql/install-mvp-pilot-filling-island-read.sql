-- Install only after the approved pilot islands and exact Location grants are provisioned.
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
        OR to_regprocedure('mvp_terminal_read.append_read(uuid)') IS NULL THEN
        RAISE EXCEPTION 'The previously approved local pilot is required.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

CREATE TABLE IF NOT EXISTS mvp_terminal_read.filling_island_receipts (
    event_id uuid PRIMARY KEY REFERENCES mvp_terminal_read.receipts (event_id),
    requested_location_id uuid,
    location_ids uuid[] NOT NULL,
    result_count integer GENERATED ALWAYS AS (cardinality(location_ids)) STORED,
    CHECK (cardinality(location_ids) <= 500 AND array_position(location_ids, NULL) IS NULL),
    CHECK (requested_location_id IS NULL OR location_ids = ARRAY[requested_location_id])
);
REVOKE ALL ON mvp_terminal_read.filling_island_receipts FROM PUBLIC;
GRANT INSERT (event_id, requested_location_id, location_ids)
    ON mvp_terminal_read.filling_island_receipts TO mega_mvp_terminal_reader;
CREATE OR REPLACE TRIGGER mvp_filling_island_receipt_append_only
BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_terminal_read.filling_island_receipts
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.reject_receipt_mutation();
ALTER TABLE mvp_terminal_read.filling_island_receipts ENABLE ALWAYS TRIGGER mvp_filling_island_receipt_append_only;

CREATE OR REPLACE TRIGGER mvp_filling_island_read_lock
BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON maintenance."Locations"
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.lock_source_change();
ALTER TABLE maintenance."Locations" ENABLE ALWAYS TRIGGER mvp_filling_island_read_lock;
GRANT SELECT ("Id", "TerminalId", "DisplayName") ON maintenance."Locations" TO mega_mvp_terminal_reader;

CREATE OR REPLACE FUNCTION mvp_terminal_read.read_filling_islands(
    account_id uuid, session_id uuid, terminal_id uuid, location_id uuid
) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $read$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    allowed_terminal record;
    islands jsonb;
    location_ids uuid[];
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
    WHERE t."Id" = read_filling_islands.terminal_id AND g."AccountId" = proof."ActorAccountId"
        AND g."AccountKind" = 2 AND g."ScopeKind" = 2 AND g."RoleCode" IN (1, 2) AND g."AccessMode" = 1
        AND p."OperationKey" = 'customer.inventory.read' AND p."ResourceSelectorKind" = 2
        AND p."ResourceKind" = 1 AND p."ResourceId" = t."Id" AND maintenance.authority_permission_live(p."Id");
    IF NOT FOUND THEN
        RETURN NULL;
    END IF;

    WITH eligible AS (
        SELECT DISTINCT l."Id", l."DisplayName"
        FROM mvp_pilot_authority.filling_islands registered
        JOIN maintenance."Locations" l ON l."Id" = registered.location_id AND l."TerminalId" = registered.terminal_id
        JOIN maintenance."AccountPermissionGrants" p ON p."Id" = registered.read_permission_id
        JOIN maintenance."AccountTerminalGrants" g ON g."Id" = p."TerminalGrantId" AND g."TerminalId" = l."TerminalId"
        WHERE l."TerminalId" = allowed_terminal."Id" AND g."AccountId" = proof."ActorAccountId"
            AND g."AccountKind" = 2 AND g."ScopeKind" = 2 AND g."RoleCode" IN (1, 2) AND g."AccessMode" = 1
            AND g."OrganizationId" = allowed_terminal."OrganizationId"
            AND (read_filling_islands.location_id IS NULL OR l."Id" = read_filling_islands.location_id)
            AND p."OperationKey" = 'customer.inventory.read' AND p."ResourceSelectorKind" = 2
            AND p."ResourceKind" = 2 AND p."ResourceId" = l."Id" AND maintenance.authority_permission_live(p."Id")
        ORDER BY l."DisplayName", l."Id" LIMIT 501
    )
    SELECT coalesce(jsonb_agg(jsonb_build_object('id', "Id", 'displayName', "DisplayName")
                             ORDER BY "DisplayName", "Id"), '[]'::jsonb),
           coalesce(array_agg("Id" ORDER BY "DisplayName", "Id"), ARRAY[]::uuid[])
    INTO islands, location_ids FROM eligible;
    IF read_filling_islands.location_id IS NOT NULL AND cardinality(location_ids) <> 1 THEN
        RETURN NULL;
    END IF;

    INSERT INTO mvp_terminal_read.receipts (
        event_id, actor_event_id, actor_id, transaction_id, correlation_id, operation, scope_organization_id, terminal_ids
    ) VALUES (
        receipt_id, proof."Id", proof."ActorAccountId", pg_current_xact_id(), gen_random_uuid(),
        'customer.inventory.read', allowed_terminal."OrganizationId", ARRAY[allowed_terminal."Id"]
    );
    INSERT INTO mvp_terminal_read.filling_island_receipts (event_id, requested_location_id, location_ids)
    VALUES (receipt_id, read_filling_islands.location_id, location_ids);
    PERFORM mvp_terminal_read.append_read(receipt_id);
    RETURN jsonb_build_object(
        'terminal', jsonb_build_object('id', allowed_terminal."Id", 'displayName', allowed_terminal."DisplayName"),
        'islands', islands
    );
END;
$read$;
ALTER FUNCTION mvp_terminal_read.read_filling_islands(uuid, uuid, uuid, uuid) OWNER TO mega_mvp_terminal_reader;
REVOKE ALL ON FUNCTION mvp_terminal_read.read_filling_islands(uuid, uuid, uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mvp_terminal_read.read_filling_islands(uuid, uuid, uuid, uuid) TO mega_app_runtime;

DO $privileges$
BEGIN
    IF has_any_column_privilege('mega_app_runtime', 'maintenance."Locations"', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_schema_privilege('mega_app_runtime', 'mvp_pilot_authority', 'USAGE')
        OR has_any_column_privilege('mega_app_runtime', 'mvp_terminal_read.filling_island_receipts', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR pg_has_role('mega_app_runtime', 'mega_mvp_terminal_reader', 'MEMBER') THEN
        RAISE EXCEPTION 'The API runtime must be restricted to the audited pilot facade.' USING ERRCODE = '42501';
    END IF;
END;
$privileges$;
COMMIT;
