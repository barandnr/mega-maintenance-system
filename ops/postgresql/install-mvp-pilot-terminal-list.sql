-- Forward-only pilot installation. Run as the isolated cluster administrator.
BEGIN;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin'
        OR session_user <> current_user OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR EXISTS (SELECT 1 FROM pg_database WHERE datname NOT IN ('template0','template1','postgres','mega_mvp_pilot'))
        OR to_regnamespace('mvp_pilot_authority') IS NULL OR to_regnamespace('mvp_terminal_read') IS NOT NULL
        OR (SELECT max("MigrationId") FROM maintenance."__EFMigrationsHistory") IS DISTINCT FROM '20261119105238_AddAuthorityFoundation'
        OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'mega_app_runtime' AND rolcanlogin
                       AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls)) THEN
        RAISE EXCEPTION 'Expected the isolated MVP pilot and its C1-A authority installation.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

CREATE ROLE mega_mvp_terminal_reader NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE mega_mvp_terminal_audit_writer NOLOGIN NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE SCHEMA mvp_terminal_read;
REVOKE ALL ON SCHEMA mvp_terminal_read FROM PUBLIC;
GRANT USAGE ON SCHEMA mvp_terminal_read TO mega_mvp_terminal_reader, mega_mvp_terminal_audit_writer, mega_app_runtime;
GRANT USAGE ON SCHEMA maintenance TO mega_mvp_terminal_reader, mega_mvp_terminal_audit_writer;

CREATE TABLE mvp_terminal_read.receipts (
    event_id uuid PRIMARY KEY REFERENCES maintenance."AuditEvents" ("Id") DEFERRABLE INITIALLY DEFERRED,
    actor_event_id uuid NOT NULL UNIQUE REFERENCES maintenance."AuditEvents" ("Id"),
    actor_id uuid NOT NULL,
    transaction_id xid8 NOT NULL UNIQUE,
    correlation_id uuid NOT NULL UNIQUE,
    operation text NOT NULL CHECK (operation = 'customer.inventory.read'),
    scope_organization_id uuid,
    terminal_ids uuid[] NOT NULL,
    result_count integer GENERATED ALWAYS AS (cardinality(terminal_ids)) STORED,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CHECK ((scope_organization_id IS NOT NULL) = (cardinality(terminal_ids) > 0)),
    CHECK (cardinality(terminal_ids) <= 500 AND array_position(terminal_ids, NULL) IS NULL)
);
REVOKE ALL ON TABLE mvp_terminal_read.receipts FROM PUBLIC;
GRANT INSERT (event_id, actor_event_id, actor_id, transaction_id, correlation_id, operation, scope_organization_id, terminal_ids)
    ON mvp_terminal_read.receipts TO mega_mvp_terminal_reader;
GRANT SELECT ON mvp_terminal_read.receipts TO mega_mvp_terminal_audit_writer;

CREATE FUNCTION mvp_terminal_read.reject_receipt_mutation() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $immutable$
BEGIN
    RAISE EXCEPTION 'Pilot terminal read receipts are append-only.' USING ERRCODE = '42501';
END;
$immutable$;
REVOKE ALL ON FUNCTION mvp_terminal_read.reject_receipt_mutation() FROM PUBLIC;
CREATE TRIGGER mvp_terminal_receipt_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_terminal_read.receipts
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.reject_receipt_mutation();
ALTER TABLE mvp_terminal_read.receipts ENABLE ALWAYS TRIGGER mvp_terminal_receipt_append_only;

-- Keep the pilot read snapshot stable until commit without giving any read role table UPDATE privileges.
CREATE FUNCTION mvp_terminal_read.lock_source_change() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $source_lock$
BEGIN
    PERFORM pg_advisory_xact_lock(670218, 1);
    RETURN NULL;
END;
$source_lock$;
REVOKE ALL ON FUNCTION mvp_terminal_read.lock_source_change() FROM PUBLIC;
DO $register_locks$
DECLARE
    source_table regclass;
BEGIN
    FOREACH source_table IN ARRAY ARRAY[
        'maintenance."Terminals"'::regclass, 'maintenance."AccountOrganizationMemberships"'::regclass,
        'maintenance."OrganizationTerminalAssociations"'::regclass, 'maintenance."AccountTerminalGrants"'::regclass,
        'maintenance."AccountPermissionGrants"'::regclass
    ] LOOP
        EXECUTE format('CREATE TRIGGER mvp_terminal_read_lock BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE ON %s
            FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.lock_source_change()', source_table);
        EXECUTE format('ALTER TABLE %s ENABLE ALWAYS TRIGGER mvp_terminal_read_lock', source_table);
    END LOOP;
END;
$register_locks$;
CREATE TRIGGER mvp_terminal_read_account_lock BEFORE UPDATE OF "AccountKind", "IsActive" OR DELETE ON public."AspNetUsers"
FOR EACH STATEMENT EXECUTE FUNCTION mvp_terminal_read.lock_source_change();
ALTER TABLE public."AspNetUsers" ENABLE ALWAYS TRIGGER mvp_terminal_read_account_lock;

GRANT SELECT ("Id", "DisplayName") ON maintenance."Terminals" TO mega_mvp_terminal_reader;
GRANT SELECT ("Id", "AccountId", "AccountKind", "RoleCode", "ScopeKind", "TerminalId", "OrganizationId", "AccessMode")
    ON maintenance."AccountTerminalGrants" TO mega_mvp_terminal_reader;
GRANT SELECT ("Id", "TerminalGrantId", "OperationKey", "ResourceSelectorKind", "ResourceKind", "ResourceId")
    ON maintenance."AccountPermissionGrants" TO mega_mvp_terminal_reader;
GRANT EXECUTE ON FUNCTION maintenance.authority_permission_live(uuid), maintenance.record_audit_begin_actor(uuid, uuid),
    maintenance.record_audit_assert_actor() TO mega_mvp_terminal_reader;
GRANT EXECUTE ON FUNCTION maintenance.record_audit_assert_actor() TO mega_mvp_terminal_audit_writer;
GRANT INSERT ("Id", "EventKind", "ActorKind", "ActorAccountId", "TargetKind", "ScopeTerminalId", "ScopeOrganizationId",
    "ReasonCode", "RecordedAtUtc", "Outcome", "CorrelationId", "DatabaseTransactionId")
    ON maintenance."AuditEvents" TO mega_mvp_terminal_audit_writer;

CREATE FUNCTION mvp_terminal_read.append_read(receipt_id uuid) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $append$
DECLARE
    receipt mvp_terminal_read.receipts%ROWTYPE;
BEGIN
    SELECT * INTO STRICT receipt FROM mvp_terminal_read.receipts WHERE event_id = receipt_id;
    INSERT INTO maintenance."AuditEvents" (
        "Id", "EventKind", "ActorKind", "ActorAccountId", "TargetKind", "ScopeTerminalId", "ScopeOrganizationId",
        "ReasonCode", "RecordedAtUtc", "Outcome", "CorrelationId", "DatabaseTransactionId"
    ) VALUES (
        receipt.event_id, 17, 2, receipt.actor_id, 0,
        CASE WHEN receipt.result_count = 1 THEN receipt.terminal_ids[1] END, receipt.scope_organization_id,
        0, clock_timestamp(), 2, receipt.correlation_id, receipt.transaction_id
    );
END;
$append$;
ALTER FUNCTION mvp_terminal_read.append_read(uuid) OWNER TO mega_mvp_terminal_audit_writer;
REVOKE ALL ON FUNCTION mvp_terminal_read.append_read(uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mvp_terminal_read.append_read(uuid) TO mega_mvp_terminal_reader;

-- The added branch accepts only the dedicated pilot append role and an exact same-transaction receipt.
DO $install_guard$
DECLARE
    guard_oid oid := 'maintenance.record_audit_append_guard()'::regprocedure;
    definition text;
    anchor constant text := 'IF TG_OP<>''INSERT'' OR TG_LEVEL<>''ROW'' OR current_user<>''mega_record_audit_writer'' THEN';
    read_branch constant text := $branch$
        IF current_user = 'mega_mvp_terminal_audit_writer' THEN
            IF TG_RELID <> 'maintenance."AuditEvents"'::regclass OR TG_WHEN <> 'BEFORE'
                OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' OR NEW."EventKind" <> 17
                OR NEW."ActorKind" <> 2 OR NEW."Outcome" <> 2 OR NEW."ReasonCode" <> 0
                OR NEW."TargetKind" <> 0 OR NEW."AuthorityTargetKind" <> 0
                OR num_nonnulls(NEW."RelatedGrantId", NEW."RelatedResponsibilityId", NEW."ActorValidUntilUtc") <> 0 THEN
                RAISE EXCEPTION 'Invalid pilot terminal read event.' USING ERRCODE = '42501';
            END IF;
            proof := maintenance.record_audit_assert_actor();
            IF NOT EXISTS (SELECT 1 FROM mvp_terminal_read.receipts r
                WHERE r.event_id = NEW."Id" AND r.actor_event_id = proof."Id"
                    AND r.actor_id = proof."ActorAccountId" AND r.actor_id = NEW."ActorAccountId"
                    AND r.transaction_id = pg_current_xact_id() AND r.transaction_id = NEW."DatabaseTransactionId"
                    AND r.correlation_id = NEW."CorrelationId"
                    AND NEW."ScopeOrganizationId" IS NOT DISTINCT FROM r.scope_organization_id
                    AND NEW."ScopeTerminalId" IS NOT DISTINCT FROM
                        CASE WHEN r.result_count = 1 THEN r.terminal_ids[1] END) THEN
                RAISE EXCEPTION 'Matching pilot receipt and A2 actor are required.' USING ERRCODE = '23514';
            END IF;
            NEW."RecordedAtUtc" := clock_timestamp();
            RETURN NEW;
        END IF;
    $branch$;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid = guard_oid
        AND proowner = 'mega_pilot_migration'::regrole AND NOT prosecdef
        AND md5(btrim(regexp_replace(prosrc, '[[:space:]]+', ' ', 'g'))) = '41d70836a756c44ba3800e526912a72c') THEN
        RAISE EXCEPTION 'Unexpected C1-A audit guard; the pilot read branch was not installed.' USING ERRCODE = '42501';
    END IF;
    definition := replace(pg_get_functiondef(guard_oid), anchor, read_branch || anchor);
    IF strpos(definition, read_branch) = 0 THEN
        RAISE EXCEPTION 'Pilot read audit guard anchor did not match.' USING ERRCODE = '42501';
    END IF;
    EXECUTE definition;
END;
$install_guard$;

CREATE FUNCTION mvp_terminal_read.list_terminals(account_id uuid, session_id uuid) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $list$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    result jsonb;
    terminal_ids uuid[];
    organization_id uuid;
    receipt_id uuid := gen_random_uuid();
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR session_user <> 'mega_app_runtime'
        OR current_setting('transaction_isolation') <> 'read committed' THEN
        RAISE EXCEPTION 'Pilot runtime and READ COMMITTED are required.' USING ERRCODE = '42501';
    END IF;
    PERFORM pg_advisory_xact_lock_shared(670218, 1);
    PERFORM maintenance.record_audit_begin_actor(account_id, session_id);
    proof := maintenance.record_audit_assert_actor();

    WITH eligible AS (
        SELECT DISTINCT t."Id", t."DisplayName", g."OrganizationId"
        FROM maintenance."AccountTerminalGrants" g
        JOIN maintenance."AccountPermissionGrants" p ON p."TerminalGrantId" = g."Id"
        JOIN maintenance."Terminals" t ON t."Id" = g."TerminalId"
        WHERE g."AccountId" = proof."ActorAccountId" AND g."AccountKind" = 2
            AND g."ScopeKind" = 2 AND g."RoleCode" IN (1, 2) AND g."AccessMode" = 1
            AND p."OperationKey" = 'customer.inventory.read' AND p."ResourceSelectorKind" = 2
            AND p."ResourceKind" = 1 AND p."ResourceId" = t."Id"
            AND maintenance.authority_permission_live(p."Id")
        ORDER BY t."DisplayName", t."Id"
        LIMIT 501
    )
    SELECT coalesce(jsonb_agg(jsonb_build_object('id', "Id", 'displayName', "DisplayName")
                             ORDER BY "DisplayName", "Id"), '[]'::jsonb),
           coalesce(array_agg("Id" ORDER BY "DisplayName", "Id"), ARRAY[]::uuid[]),
           (array_agg("OrganizationId"))[1]
    INTO result, terminal_ids, organization_id FROM eligible;

    INSERT INTO mvp_terminal_read.receipts (
        event_id, actor_event_id, actor_id, transaction_id, correlation_id, operation, scope_organization_id, terminal_ids
    ) VALUES (
        receipt_id, proof."Id", proof."ActorAccountId", pg_current_xact_id(), gen_random_uuid(),
        'customer.inventory.read', organization_id, terminal_ids
    );
    PERFORM mvp_terminal_read.append_read(receipt_id);
    RETURN result;
END;
$list$;
ALTER FUNCTION mvp_terminal_read.list_terminals(uuid, uuid) OWNER TO mega_mvp_terminal_reader;
REVOKE ALL ON FUNCTION mvp_terminal_read.list_terminals(uuid, uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mvp_terminal_read.list_terminals(uuid, uuid) TO mega_app_runtime;

DO $privileges$
BEGIN
    IF has_table_privilege('mega_app_runtime', 'maintenance."Terminals"', 'SELECT')
        OR has_any_column_privilege('mega_app_runtime', 'mvp_terminal_read.receipts', 'SELECT,INSERT,UPDATE,REFERENCES')
        OR has_function_privilege('mega_app_runtime', 'mvp_terminal_read.append_read(uuid)', 'EXECUTE')
        OR pg_has_role('mega_app_runtime', 'mega_mvp_terminal_reader', 'MEMBER')
        OR pg_has_role('mega_app_runtime', 'mega_mvp_terminal_audit_writer', 'MEMBER') THEN
        RAISE EXCEPTION 'Pilot runtime must be restricted to the audited terminal facade.' USING ERRCODE = '42501';
    END IF;
END;
$privileges$;
COMMIT;
