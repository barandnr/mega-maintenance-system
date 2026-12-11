-- Included by the guarded pilot installer. Preserve the pilot's separately scoped read evidence.
DO $compatibility$
DECLARE
    legacy_guard text := (SELECT definition FROM pg_temp.mvp_pilot_prior_guard);
    append_guard text := pg_get_functiondef('maintenance.record_audit_append_guard()'::regprocedure);
    completion text := pg_get_functiondef('maintenance.inventory_read_require_complete()'::regprocedure);
    append_anchor constant text := 'IF TG_OP<>''INSERT'' OR TG_LEVEL<>''ROW'' OR current_user<>''mega_record_audit_writer'' THEN';
    legacy_anchor constant text := 'IF current_user = ''mega_mvp_terminal_audit_writer'' THEN';
    target_anchor constant text := 'ELSIF TG_RELID = ''maintenance."InventoryReadAuditDetails"''::regclass THEN';
    check_anchor constant text := 'SELECT a."EventKind" = 17 AND a."ActorKind" = 2 AND a."Outcome" = 2 AND a."ReasonCode" = 0';
    legacy_start integer := strpos(legacy_guard, legacy_anchor);
    legacy_end integer := strpos(legacy_guard, append_anchor);
    target_branch constant text := $target$
    ELSIF TG_RELID = 'mvp_terminal_read.receipts'::regclass THEN
        event_id := NEW.event_id;
    $target$;
    receipt_branch constant text := $receipt$
    -- A pilot event must have its own exact receipt and may never substitute for a C2b receipt.
    <<pilot_binding>>
    DECLARE
        expected_event constant uuid := event_id;
    BEGIN
    IF TG_RELID <> 'maintenance."InventoryReadAuditDetails"'::regclass
        AND EXISTS (SELECT 1 FROM mvp_terminal_read.receipts r WHERE r.event_id = expected_event) THEN
        IF EXISTS (SELECT 1 FROM maintenance."InventoryReadAuditDetails" d WHERE d."AuditEventId" = expected_event)
            OR NOT EXISTS (
                SELECT 1
                FROM mvp_terminal_read.receipts r
                JOIN maintenance."AuditEvents" a ON a."Id" = r.event_id
                JOIN maintenance."AuditEvents" actor ON actor."Id" = r.actor_event_id
                WHERE r.event_id = expected_event AND r.transaction_id = pg_current_xact_id()
                    AND r.operation = 'customer.inventory.read'
                    AND a."EventKind" = 17 AND a."ActorKind" = 2 AND a."Outcome" = 2 AND a."ReasonCode" = 0
                    AND a."TargetKind" = 0 AND a."AuthorityTargetKind" = 0
                    AND a."TargetAssetId" IS NULL AND a."TargetInstallationId" IS NULL
                    AND a."ActorAccountId" = r.actor_id AND a."CorrelationId" = r.correlation_id
                    AND a."DatabaseTransactionId" = r.transaction_id
                    AND a."ScopeOrganizationId" IS NOT DISTINCT FROM r.scope_organization_id
                    AND a."ScopeTerminalId" IS NOT DISTINCT FROM
                        CASE WHEN r.result_count = 1 THEN r.terminal_ids[1] END
                    AND actor."EventKind" = 1 AND actor."ActorKind" = 2
                    AND actor."ActorAccountId" = r.actor_id AND actor."DatabaseTransactionId" = r.transaction_id
                    AND actor."CorrelationId" <> r.correlation_id
            ) THEN
            RAISE EXCEPTION 'Pilot read does not match its exact receipt and validated actor.' USING ERRCODE = '23514';
        END IF;
        RETURN NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM mvp_terminal_read.receipts r WHERE r.event_id = expected_event) THEN
        RAISE EXCEPTION 'A protected C2b receipt cannot share a pilot audit event.' USING ERRCODE = '23514';
    END IF;
    END pilot_binding;
    $receipt$;
BEGIN
    IF legacy_start <= 0 OR legacy_end <= legacy_start
        OR strpos(append_guard, legacy_anchor) <> 0
        OR length(append_guard) - length(replace(append_guard, append_anchor, '')) <> length(append_anchor)
        OR length(completion) - length(replace(completion, target_anchor, '')) <> length(target_anchor)
        OR length(completion) - length(replace(completion, check_anchor, '')) <> length(check_anchor) THEN
        RAISE EXCEPTION 'The audited pilot and C2b function boundaries do not match.' USING ERRCODE = '42501';
    END IF;
    EXECUTE replace(append_guard, append_anchor,
        substr(legacy_guard, legacy_start, legacy_end - legacy_start) || append_anchor);
    EXECUTE replace(replace(completion, target_anchor, target_branch || target_anchor),
        check_anchor, receipt_branch || check_anchor);
END;
$compatibility$;

GRANT USAGE ON SCHEMA mvp_terminal_read TO mega_inventory_read_append_owner;
GRANT SELECT (event_id, actor_event_id, actor_id, transaction_id, correlation_id, operation,
    scope_organization_id, terminal_ids, result_count)
    ON mvp_terminal_read.receipts TO mega_inventory_read_append_owner;
CREATE CONSTRAINT TRIGGER mvp_read_receipt_complete AFTER INSERT ON mvp_terminal_read.receipts
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION maintenance.inventory_read_require_complete();
ALTER TABLE mvp_terminal_read.receipts ENABLE ALWAYS TRIGGER mvp_read_receipt_complete;
