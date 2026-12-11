-- Run as the isolated cluster administrator while mvp-pilot-operator has an active A2 session.
BEGIN ISOLATION LEVEL SERIALIZABLE;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin'
        OR session_user <> current_user OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR to_regclass('mvp_pilot_authority.approval') IS NULL
        OR to_regprocedure('mvp_terminal_read.list_terminals(uuid,uuid)') IS NULL THEN
        RAISE EXCEPTION 'The approved isolated pilot is required.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

-- Locations have no kind column. Register the exact pilot records that represent filling islands.
CREATE TABLE IF NOT EXISTS mvp_pilot_authority.filling_islands (
    location_id uuid PRIMARY KEY,
    terminal_id uuid NOT NULL,
    read_permission_id uuid UNIQUE,
    grant_transaction xid8,
    FOREIGN KEY (terminal_id, location_id) REFERENCES maintenance."Locations" ("TerminalId", "Id"),
    CHECK (read_permission_id IS NOT NULL OR grant_transaction IS NULL)
);
REVOKE ALL ON mvp_pilot_authority.filling_islands FROM PUBLIC;
GRANT SELECT ON mvp_pilot_authority.filling_islands TO mega_record_audit_writer, mega_mvp_terminal_reader;
GRANT USAGE ON SCHEMA mvp_pilot_authority TO mega_mvp_terminal_reader;

DO $seed$
DECLARE
    approved mvp_pilot_authority.approval%ROWTYPE;
    operator_session uuid;
    island record;
BEGIN
    SELECT * INTO STRICT approved FROM mvp_pilot_authority.approval;
    IF NOT EXISTS (SELECT 1 FROM public."AspNetUsers"
                   WHERE "Id" = approved.operator_id AND "UserName" = 'mvp-pilot-operator' AND "AccountKind" = 1)
        OR NOT EXISTS (SELECT 1 FROM public."AspNetUsers"
                       WHERE "Id" = approved.customer_id AND "UserName" = 'mvp-pilot-tester' AND "AccountKind" = 2)
        OR approved.terminal_id <> 'df77bea1-47c0-4991-8b89-b4d6b6b8da68'
        OR NOT EXISTS (SELECT 1 FROM maintenance."Terminals"
                       WHERE "Id" = 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f' AND "DisplayName" = 'Pilot Terminal B')
        OR NOT maintenance.authority_permission_live(approved.management_permission_id)
        OR NOT maintenance.authority_permission_live(approved.read_permission_id) THEN
        RAISE EXCEPTION 'Unexpected pilot terminal or operator approval.' USING ERRCODE = '42501';
    END IF;
    SELECT "Id" INTO STRICT operator_session FROM public."UserSessions"
    WHERE "UserId" = approved.operator_id AND "RevokedAtUtc" IS NULL
        AND "IdleExpiresAtUtc" > clock_timestamp() AND "AbsoluteExpiresAtUtc" > clock_timestamp();

    IF (SELECT count(*) FROM mvp_pilot_authority.filling_islands) < 5 THEN
        PERFORM maintenance.record_audit_begin_actor(approved.operator_id, operator_session);
    END IF;
    FOR island IN SELECT * FROM (VALUES
        ('f4110000-0000-4000-8000-000000000a01'::uuid, approved.terminal_id, U&'Pilot A Dolum Adas\0131 1', true),
        ('f4110000-0000-4000-8000-000000000a02'::uuid, approved.terminal_id, U&'Pilot A Dolum Adas\0131 2', true),
        ('f4110000-0000-4000-8000-000000000a03'::uuid, approved.terminal_id, U&'Pilot A Dolum Adas\0131 3', true),
        ('f4110000-0000-4000-8000-000000000b01'::uuid, 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f'::uuid, U&'Pilot B Dolum Adas\0131 1', false),
        ('f4110000-0000-4000-8000-000000000b02'::uuid, 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f'::uuid, U&'Pilot B Dolum Adas\0131 2', false)
    ) AS items(location_id, terminal_id, display_name, approved_for_customer)
    LOOP
        IF NOT EXISTS (SELECT 1 FROM maintenance."Locations" WHERE "Id" = island.location_id) THEN
            IF EXISTS (SELECT 1 FROM maintenance."Locations"
                       WHERE "TerminalId" = island.terminal_id AND "DisplayName" = island.display_name) THEN
                RAISE EXCEPTION 'A different location already uses the pilot name.';
            END IF;
            INSERT INTO maintenance."Locations" ("Id", "TerminalId", "DisplayName", "CreatedAtUtc")
            VALUES (island.location_id, island.terminal_id, island.display_name, clock_timestamp());
        END IF;
        IF NOT EXISTS (SELECT 1 FROM maintenance."Locations" WHERE "Id" = island.location_id
            AND "TerminalId" = island.terminal_id AND "DisplayName" = island.display_name AND "ParentId" IS NULL) THEN
            RAISE EXCEPTION 'A pilot island differs from its approved record.';
        END IF;
        INSERT INTO mvp_pilot_authority.filling_islands (location_id, terminal_id, read_permission_id)
        VALUES (island.location_id, island.terminal_id,
                CASE WHEN island.approved_for_customer THEN md5(island.location_id::text || ':mvp-island-read')::uuid END)
        ON CONFLICT (location_id) DO NOTHING;
    END LOOP;
    IF (SELECT count(*) FROM mvp_pilot_authority.filling_islands) <> 5
        OR (SELECT count(*) FROM mvp_pilot_authority.filling_islands
            WHERE terminal_id = approved.terminal_id AND read_permission_id IS NOT NULL) <> 3 THEN
        RAISE EXCEPTION 'Expected exactly five registered pilot islands and three approved island grants.';
    END IF;
END;
$seed$;
COMMIT;

BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';

-- Extend only the pilot management source restriction. The C1-A checks and all trigger audits still run.
DO $permission_guard$
DECLARE
    guard_oid oid := 'maintenance.authority_write_guard()'::regprocedure;
    definition text := pg_get_functiondef(guard_oid);
    anchor constant text := 'AND (a.provisioning_transaction <> pg_current_xact_id() OR a.read_permission_id <> NEW."Id"';
    island_binding constant text := $binding$
        AND NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.filling_islands i
            WHERE i.grant_transaction = pg_current_xact_id() AND i.read_permission_id = NEW."Id"
                AND a.operator_id = proof."ActorAccountId" AND a.customer_terminal_grant_id = NEW."TerminalGrantId"
                AND i.terminal_id = a.terminal_id AND NEW."AssignmentKind" = 2
                AND NEW."OperationKey" = 'customer.inventory.read' AND NEW."ResourceSelectorKind" = 2
                AND NEW."ResourceKind" = 2 AND NEW."ResourceId" = i.location_id AND NOT NEW."MayDelegate"
                AND NEW."SourcePermissionGrantId" = a.management_permission_id
                AND NEW."DelegationAuthorityPermissionGrantId" IS NULL)
    $binding$;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid = guard_oid
        AND proowner = 'mega_record_audit_writer'::regrole AND NOT prosecdef)
        OR (length(definition) - length(replace(definition, anchor, ''))) <> length(anchor)
        OR strpos(definition, 'Pilot management only authorizes the approved terminal record read.') = 0 THEN
        RAISE EXCEPTION 'Expected the installed, constrained pilot authority guard.' USING ERRCODE = '42501';
    END IF;
    IF strpos(definition, island_binding || anchor) = 0 THEN
        EXECUTE replace(definition, anchor, island_binding || anchor);
    END IF;
END;
$permission_guard$;

DO $prepare_grants$
DECLARE
    approved mvp_pilot_authority.approval%ROWTYPE;
    operator_session uuid;
BEGIN
    SELECT * INTO STRICT approved FROM mvp_pilot_authority.approval;
    IF EXISTS (SELECT 1 FROM mvp_pilot_authority.filling_islands
               WHERE read_permission_id IS NOT NULL AND grant_transaction IS NULL) THEN
        SELECT "Id" INTO STRICT operator_session FROM public."UserSessions"
        WHERE "UserId" = approved.operator_id AND "RevokedAtUtc" IS NULL
            AND "IdleExpiresAtUtc" > clock_timestamp() AND "AbsoluteExpiresAtUtc" > clock_timestamp();
        PERFORM maintenance.record_audit_begin_actor(approved.operator_id, operator_session);
        UPDATE mvp_pilot_authority.filling_islands
        SET grant_transaction = pg_current_xact_id()
        WHERE terminal_id = approved.terminal_id AND read_permission_id IS NOT NULL AND grant_transaction IS NULL;
    END IF;
END;
$prepare_grants$;

SET LOCAL ROLE mega_record_audit_writer;
INSERT INTO maintenance."AccountPermissionGrants" (
    "Id", "TerminalGrantId", "OperationKey", "ResourceSelectorKind", "ResourceKind", "ResourceId",
    "MayDelegate", "AssignmentKind", "SourcePermissionGrantId"
)
SELECT i.read_permission_id, a.customer_terminal_grant_id, 'customer.inventory.read', 2, 2, i.location_id,
       false, 2, a.management_permission_id
FROM mvp_pilot_authority.filling_islands i JOIN mvp_pilot_authority.approval a ON a.terminal_id = i.terminal_id
WHERE i.grant_transaction = pg_current_xact_id();
RESET ROLE;
SET CONSTRAINTS ALL IMMEDIATE;

DO $verify_grants$
BEGIN
    IF (SELECT count(*) FROM mvp_pilot_authority.filling_islands i
        JOIN mvp_pilot_authority.approval a ON a.terminal_id = i.terminal_id
        JOIN maintenance."AccountPermissionGrants" p ON p."Id" = i.read_permission_id
        WHERE p."TerminalGrantId" = a.customer_terminal_grant_id AND p."ResourceKind" = 2
            AND p."ResourceSelectorKind" = 2 AND p."ResourceId" = i.location_id
            AND p."OperationKey" = 'customer.inventory.read' AND NOT p."MayDelegate"
            AND maintenance.authority_permission_live(p."Id")) <> 3 THEN
        RAISE EXCEPTION 'Expected three exact current island read grants for the approved pilot customer.';
    END IF;
END;
$verify_grants$;
COMMIT;
