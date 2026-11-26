-- Installed only by the checked, transactional C2b Maintenance migration.
CREATE TABLE maintenance."InventoryReadAuditDetails" (
    "AuditEventId" uuid NOT NULL,
    "ActorValidationEventId" uuid NOT NULL,
    "ActorAccountId" uuid NOT NULL,
    "DatabaseTransactionId" xid8 NOT NULL,
    "CorrelationId" uuid NOT NULL,
    "OperationCode" smallint NOT NULL,
    "PolicyVersion" integer NOT NULL,
    "ProjectionCode" smallint NOT NULL,
    "AccessMode" smallint NOT NULL,
    "ReadKind" smallint NOT NULL,
    "ScopeTerminalId" uuid NOT NULL,
    "ScopeOrganizationId" uuid,
    "ScopeAssociationId" uuid,
    "AsOfUtc" timestamp with time zone,
    "TargetKind" smallint NOT NULL,
    "TargetResourceId" uuid,
    "ResultCount" bigint NOT NULL,
    "ObservedAtUtc" timestamp with time zone NOT NULL,
    "BindingDigest" bytea NOT NULL,
    CONSTRAINT "PK_InventoryReadAuditDetails" PRIMARY KEY ("AuditEventId"),
    CONSTRAINT "UX_InventoryReadAuditDetails_ActorValidationEventId" UNIQUE ("ActorValidationEventId"),
    CONSTRAINT "UX_InventoryReadAuditDetails_CorrelationId" UNIQUE ("CorrelationId"),
    CONSTRAINT "FK_InventoryReadAuditDetails_AuditEvent" FOREIGN KEY ("AuditEventId")
        REFERENCES maintenance."AuditEvents" ("Id") ON DELETE NO ACTION DEFERRABLE INITIALLY DEFERRED,
    CONSTRAINT "FK_InventoryReadAuditDetails_ActorValidation" FOREIGN KEY ("ActorValidationEventId")
        REFERENCES maintenance."AuditEvents" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_InventoryReadAuditDetails_Association" FOREIGN KEY ("ScopeAssociationId", "ScopeOrganizationId", "ScopeTerminalId")
        REFERENCES maintenance."OrganizationTerminalAssociations" ("Id", "OrganizationId", "TerminalId") ON DELETE RESTRICT,
    CONSTRAINT "CK_InventoryReadAuditDetails_Identity" CHECK (
        NOT ('00000000-0000-0000-0000-000000000000'::uuid = ANY(array_remove(ARRAY[
            "AuditEventId", "ActorValidationEventId", "ActorAccountId", "CorrelationId",
            "ScopeTerminalId", "ScopeOrganizationId", "ScopeAssociationId", "TargetResourceId"
        ], NULL)))),
    CONSTRAINT "CK_InventoryReadAuditDetails_Operation" CHECK (
        "PolicyVersion" = 1 AND "ReadKind" BETWEEN 1 AND 6 AND "ProjectionCode" = "AccessMode"
        AND (("OperationCode" IN (1,3) AND "AccessMode" = 1) OR ("OperationCode" IN (2,4) AND "AccessMode" = 2))),
    CONSTRAINT "CK_InventoryReadAuditDetails_Scope" CHECK (
        ("OperationCode" IN (1,2) AND "ScopeOrganizationId" IS NOT NULL AND "ScopeAssociationId" IS NOT NULL)
        OR ("OperationCode" IN (3,4) AND "ScopeOrganizationId" IS NULL AND "ScopeAssociationId" IS NULL)),
    CONSTRAINT "CK_InventoryReadAuditDetails_Time" CHECK (
        isfinite("ObservedAtUtc") AND (("AccessMode" = 1 AND "AsOfUtc" IS NULL)
            OR ("AccessMode" = 2 AND "AsOfUtc" IS NOT NULL AND isfinite("AsOfUtc")))),
    CONSTRAINT "CK_InventoryReadAuditDetails_Target" CHECK (
        ("ReadKind" = 1 AND "TargetResourceId" IS NOT NULL
            AND "TargetKind" = CASE "AccessMode" WHEN 1 THEN 7 WHEN 2 THEN 8 END)
        OR ("ReadKind" <> 1 AND "TargetKind" = 0 AND "TargetResourceId" IS NULL)),
    CONSTRAINT "CK_InventoryReadAuditDetails_Count" CHECK ("ResultCount" >= 0 AND ("ReadKind" <> 1 OR "ResultCount" = 1)),
    CONSTRAINT "CK_InventoryReadAuditDetails_Digest" CHECK (octet_length("BindingDigest") = 32)
);

CREATE SEQUENCE maintenance.inventory_read_attempt_nonce AS bigint CACHE 1 NO CYCLE;

CREATE FUNCTION maintenance.inventory_read_receipt_guard() RETURNS trigger
LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $receipt_guard$
DECLARE
    actor maintenance."AuditEvents"%ROWTYPE;
BEGIN
    IF TG_RELID <> 'maintenance."InventoryReadAuditDetails"'::regclass OR TG_WHEN <> 'BEFORE'
        OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' OR current_user <> 'mega_inventory_read_facade_owner' THEN
        RAISE EXCEPTION 'Inventory read details are append-only and require the protected facade.' USING ERRCODE = '42501';
    END IF;
    actor := maintenance.record_audit_assert_actor();
    IF NEW."ActorValidationEventId" IS DISTINCT FROM actor."Id"
        OR NEW."ActorAccountId" IS DISTINCT FROM actor."ActorAccountId"
        OR NEW."DatabaseTransactionId" IS DISTINCT FROM pg_current_xact_id()
        OR NEW."CorrelationId" IS NOT DISTINCT FROM actor."CorrelationId"
        OR NEW."ObservedAtUtc" < actor."RecordedAtUtc" OR NEW."ObservedAtUtc" >= actor."ActorValidUntilUtc"
        OR NEW."ObservedAtUtc" > clock_timestamp() THEN
        RAISE EXCEPTION 'Inventory read receipt does not match its validated transaction actor.' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$receipt_guard$;

CREATE OR REPLACE FUNCTION maintenance.record_audit_append_guard() RETURNS trigger
LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    receipt maintenance."InventoryReadAuditDetails"%ROWTYPE;
BEGIN
    IF TG_RELID = 'maintenance."AuditEvents"'::regclass AND TG_WHEN = 'BEFORE'
        AND TG_OP = 'INSERT' AND TG_LEVEL = 'ROW'
        AND current_user = 'mega_inventory_read_append_owner' THEN
        IF NEW."EventKind" IS DISTINCT FROM 17 THEN
            RAISE EXCEPTION 'The protected inventory append owner is limited to inventory reads.' USING ERRCODE = '42501';
        END IF;
        SELECT * INTO receipt FROM maintenance."InventoryReadAuditDetails"
            WHERE "AuditEventId" = NEW."Id" AND "DatabaseTransactionId" = pg_current_xact_id();
        IF NOT FOUND THEN
            RAISE EXCEPTION 'A protected inventory read receipt in this transaction is required.' USING ERRCODE = '42501';
        END IF;
        proof := maintenance.record_audit_assert_actor();
        NEW."RecordedAtUtc" := clock_timestamp();
        NEW."DatabaseTransactionId" := pg_current_xact_id();
        IF proof."Id" IS DISTINCT FROM receipt."ActorValidationEventId"
            OR proof."ActorAccountId" IS DISTINCT FROM receipt."ActorAccountId"
            OR NEW."ActorKind" <> 2 OR NEW."Outcome" <> 2 OR NEW."ReasonCode" <> 0
            OR NEW."AuthorityTargetKind" <> 0 OR NEW."RelatedResponsibilityId" IS NOT NULL
            OR NEW."ActorValidUntilUtc" IS NOT NULL OR receipt."ObservedAtUtc" > NEW."RecordedAtUtc"
            OR ROW(NEW."ActorAccountId", NEW."CorrelationId", NEW."ScopeTerminalId", NEW."ScopeOrganizationId",
                NEW."TargetKind", NEW."TargetAssetId", NEW."TargetInstallationId")
                IS DISTINCT FROM ROW(receipt."ActorAccountId", receipt."CorrelationId", receipt."ScopeTerminalId",
                    receipt."ScopeOrganizationId", receipt."TargetKind"::integer,
                    CASE WHEN receipt."TargetKind" = 7 THEN receipt."TargetResourceId" END,
                    CASE WHEN receipt."TargetKind" = 8 THEN receipt."TargetResourceId" END) THEN
            RAISE EXCEPTION 'Inventory read audit does not match its protected receipt.' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;

    IF TG_OP<>'INSERT' OR TG_LEVEL<>'ROW' OR current_user<>'mega_record_audit_writer' THEN
        RAISE EXCEPTION 'Record evidence is append-only and requires its protected writer.' USING ERRCODE='42501';
    END IF;
    IF TG_TABLE_NAME='AuditEvents' THEN
        NEW."RecordedAtUtc":=clock_timestamp(); NEW."DatabaseTransactionId":=pg_current_xact_id();
        IF NEW."EventKind"<>1 THEN
            proof:=maintenance.record_audit_assert_actor();
            IF NEW."ActorKind"<>2 OR NEW."ActorAccountId" IS DISTINCT FROM proof."ActorAccountId"
                OR NEW."CorrelationId"<>proof."CorrelationId"
                OR NOT ((NEW."AuthorityTargetKind"=0 AND NEW."EventKind" IN (2,3))
                    OR (NEW."AuthorityTargetKind" BETWEEN 1 AND 4 AND NEW."EventKind" IN (10,11,12,13,15) AND pg_trigger_depth()>=2)) THEN
                RAISE EXCEPTION 'Invalid record audit context.' USING ERRCODE='23514';
            END IF;
        ELSIF NEW."AuthorityTargetKind"<>0 THEN
            RAISE EXCEPTION 'Actor evidence cannot carry authority.' USING ERRCODE='23514';
        END IF;
    ELSIF TG_TABLE_NAME='RecordResponsibilities' THEN
        proof:=maintenance.record_audit_assert_actor();
        IF NEW."OriginKind"<>2 OR NEW."CreatedByAccountId" IS DISTINCT FROM proof."ActorAccountId" THEN
            RAISE EXCEPTION 'Invalid responsibility actor.' USING ERRCODE='23514';
        END IF;
        NEW."ObservedAtUtc":=clock_timestamp();
        NEW."CreatedRecordedAtUtc":=NEW."ObservedAtUtc";
    ELSE RAISE EXCEPTION 'Invalid evidence trigger context.' USING ERRCODE='42501';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE FUNCTION maintenance.append_inventory_read(p_receipt uuid) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $append_read$
DECLARE
    receipt maintenance."InventoryReadAuditDetails"%ROWTYPE;
BEGIN
    SELECT * INTO receipt FROM maintenance."InventoryReadAuditDetails"
        WHERE "AuditEventId" = p_receipt AND "DatabaseTransactionId" = pg_current_xact_id();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Inventory audit append requires a protected current transaction receipt.' USING ERRCODE = '42501';
    END IF;
    INSERT INTO maintenance."AuditEvents" ("Id", "EventKind", "ActorKind", "ActorAccountId", "TargetKind",
        "TargetAssetId", "TargetInstallationId", "ScopeTerminalId", "ScopeOrganizationId",
        "Outcome", "ReasonCode", "CorrelationId", "DatabaseTransactionId", "RecordedAtUtc")
    VALUES (receipt."AuditEventId", 17, 2, receipt."ActorAccountId", receipt."TargetKind",
        CASE WHEN receipt."TargetKind" = 7 THEN receipt."TargetResourceId" END,
        CASE WHEN receipt."TargetKind" = 8 THEN receipt."TargetResourceId" END,
        receipt."ScopeTerminalId", receipt."ScopeOrganizationId", 2, 0, receipt."CorrelationId",
        receipt."DatabaseTransactionId", clock_timestamp());
END;
$append_read$;

CREATE FUNCTION maintenance.inventory_read_require_complete() RETURNS trigger
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $read_complete$
DECLARE
    event_id uuid;
    bound boolean;
BEGIN
    IF TG_WHEN <> 'AFTER' OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' THEN
        RAISE EXCEPTION 'Invalid inventory read completion trigger context.' USING ERRCODE = '42501';
    END IF;
    IF TG_RELID = 'maintenance."AuditEvents"'::regclass THEN
        IF NEW."EventKind" IS DISTINCT FROM 17 THEN
            RAISE EXCEPTION 'Unexpected inventory read event kind.' USING ERRCODE = '42501';
        END IF;
        event_id := NEW."Id";
    ELSIF TG_RELID = 'maintenance."InventoryReadAuditDetails"'::regclass THEN
        event_id := NEW."AuditEventId";
    ELSE
        RAISE EXCEPTION 'Unexpected inventory read completion target.' USING ERRCODE = '42501';
    END IF;

    SELECT a."EventKind" = 17 AND a."ActorKind" = 2 AND a."Outcome" = 2 AND a."ReasonCode" = 0
        AND a."AuthorityTargetKind" = 0 AND actor."EventKind" = 1 AND actor."ActorKind" = 2
        AND actor."ActorAccountId" = d."ActorAccountId" AND actor."DatabaseTransactionId" = d."DatabaseTransactionId"
        AND actor."CorrelationId" <> d."CorrelationId" AND a."ActorAccountId" = d."ActorAccountId"
        AND a."DatabaseTransactionId" = d."DatabaseTransactionId" AND a."CorrelationId" = d."CorrelationId"
        AND a."ScopeTerminalId" = d."ScopeTerminalId"
        AND a."ScopeOrganizationId" IS NOT DISTINCT FROM d."ScopeOrganizationId"
        AND a."TargetKind" = d."TargetKind" AND coalesce(a."TargetAssetId", a."TargetInstallationId") IS NOT DISTINCT FROM d."TargetResourceId"
        AND d."ObservedAtUtc" BETWEEN actor."RecordedAtUtc" AND a."RecordedAtUtc"
    INTO bound
    FROM maintenance."InventoryReadAuditDetails" d
    JOIN maintenance."AuditEvents" a ON a."Id" = d."AuditEventId"
    JOIN maintenance."AuditEvents" actor ON actor."Id" = d."ActorValidationEventId"
    WHERE d."AuditEventId" = event_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Inventory read requires its paired event, receipt and validated actor.' USING ERRCODE = '23503';
    END IF;
    IF bound IS DISTINCT FROM true THEN
        RAISE EXCEPTION 'Inventory read event and receipt disagree.' USING ERRCODE = '23514';
    END IF;
    RETURN NULL;
END;
$read_complete$;

REVOKE EXECUTE ON FUNCTION maintenance.inventory_read_receipt_guard(), maintenance.append_inventory_read(uuid),
    maintenance.inventory_read_require_complete() FROM PUBLIC;
CREATE TRIGGER inventory_read_receipt_insert BEFORE INSERT ON maintenance."InventoryReadAuditDetails"
    FOR EACH ROW EXECUTE FUNCTION maintenance.inventory_read_receipt_guard();
CREATE TRIGGER inventory_read_receipt_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."InventoryReadAuditDetails"
    FOR EACH STATEMENT EXECUTE FUNCTION maintenance.inventory_read_receipt_guard();
CREATE CONSTRAINT TRIGGER inventory_read_receipt_complete AFTER INSERT ON maintenance."InventoryReadAuditDetails"
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION maintenance.inventory_read_require_complete();
CREATE CONSTRAINT TRIGGER inventory_read_audit_complete AFTER INSERT ON maintenance."AuditEvents"
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW."EventKind" = 17)
    EXECUTE FUNCTION maintenance.inventory_read_require_complete();
ALTER TABLE maintenance."InventoryReadAuditDetails" ENABLE ALWAYS TRIGGER inventory_read_receipt_insert;
ALTER TABLE maintenance."InventoryReadAuditDetails" ENABLE ALWAYS TRIGGER inventory_read_receipt_append_only;
ALTER TABLE maintenance."InventoryReadAuditDetails" ENABLE ALWAYS TRIGGER inventory_read_receipt_complete;
ALTER TABLE maintenance."AuditEvents" ENABLE ALWAYS TRIGGER inventory_read_audit_complete;

GRANT USAGE ON SCHEMA maintenance TO mega_inventory_read_append_owner, mega_inventory_read_facade_owner;
GRANT CREATE ON SCHEMA maintenance TO mega_inventory_read_append_owner;
GRANT EXECUTE ON FUNCTION maintenance.append_inventory_read(uuid) TO mega_inventory_read_facade_owner;
ALTER FUNCTION maintenance.append_inventory_read(uuid) OWNER TO mega_inventory_read_append_owner;
ALTER FUNCTION maintenance.inventory_read_require_complete() OWNER TO mega_inventory_read_append_owner;
REVOKE CREATE ON SCHEMA maintenance FROM mega_inventory_read_append_owner;

GRANT SELECT ("AuditEventId", "ActorValidationEventId", "ActorAccountId", "DatabaseTransactionId",
    "CorrelationId", "OperationCode", "PolicyVersion", "ProjectionCode", "AccessMode", "ReadKind", "ScopeTerminalId",
    "ScopeOrganizationId", "ScopeAssociationId", "AsOfUtc", "TargetKind", "TargetResourceId", "ResultCount", "ObservedAtUtc", "BindingDigest")
    ON maintenance."InventoryReadAuditDetails" TO mega_inventory_read_append_owner;
GRANT INSERT ("AuditEventId", "ActorValidationEventId", "ActorAccountId", "DatabaseTransactionId",
    "CorrelationId", "OperationCode", "PolicyVersion", "ProjectionCode", "AccessMode", "ReadKind", "ScopeTerminalId",
    "ScopeOrganizationId", "ScopeAssociationId", "AsOfUtc", "TargetKind", "TargetResourceId", "ResultCount", "ObservedAtUtc", "BindingDigest")
    ON maintenance."InventoryReadAuditDetails" TO mega_inventory_read_facade_owner;
GRANT INSERT ("Id", "EventKind", "ActorKind", "ActorAccountId", "TargetKind", "TargetAssetId", "TargetInstallationId",
    "ScopeTerminalId", "ScopeOrganizationId", "Outcome", "ReasonCode", "CorrelationId", "DatabaseTransactionId", "RecordedAtUtc")
    ON maintenance."AuditEvents" TO mega_inventory_read_append_owner;
GRANT SELECT ("Id", "EventKind", "ActorKind", "ActorAccountId", "TargetKind", "TargetAssetId", "TargetInstallationId",
    "ScopeTerminalId", "ScopeOrganizationId", "Outcome", "ReasonCode", "CorrelationId", "DatabaseTransactionId", "RecordedAtUtc", "AuthorityTargetKind")
    ON maintenance."AuditEvents" TO mega_inventory_read_append_owner;
GRANT USAGE ON SEQUENCE maintenance.inventory_read_attempt_nonce TO mega_inventory_read_facade_owner;

SET LOCAL ROLE mega_record_audit_writer;
GRANT EXECUTE ON FUNCTION maintenance.record_audit_assert_actor()
    TO mega_inventory_read_append_owner, mega_inventory_read_facade_owner;
GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid, uuid) TO mega_inventory_read_facade_owner;
RESET ROLE;
