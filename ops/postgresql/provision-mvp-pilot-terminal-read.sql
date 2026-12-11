-- Run once as mega_pilot_admin on the isolated local pilot after the approved operator signs in through A2.
BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin'
        OR session_user <> current_user OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR EXISTS (SELECT 1 FROM pg_database WHERE datname NOT IN ('template0','template1','postgres','mega_mvp_pilot'))
        OR to_regnamespace('mvp_pilot_authority') IS NOT NULL
        OR (SELECT max("MigrationId") FROM maintenance."__EFMigrationsHistory") IS DISTINCT FROM '20261119105238_AddAuthorityFoundation'
        OR EXISTS (SELECT 1 FROM maintenance."AccountTerminalGrants")
        OR EXISTS (SELECT 1 FROM maintenance."AccountPermissionGrants") THEN
        RAISE EXCEPTION 'Expected an unprovisioned, isolated MVP pilot with C1-A.' USING ERRCODE = '42501';
    END IF;
END;
$target$;

CREATE SCHEMA mvp_pilot_authority;
REVOKE ALL ON SCHEMA mvp_pilot_authority FROM PUBLIC;
CREATE TABLE mvp_pilot_authority.approval (
    singleton boolean PRIMARY KEY DEFAULT true CHECK (singleton),
    operator_id uuid NOT NULL REFERENCES public."AspNetUsers" ("Id"),
    customer_id uuid NOT NULL REFERENCES public."AspNetUsers" ("Id"),
    terminal_id uuid NOT NULL REFERENCES maintenance."Terminals" ("Id"),
    organization_id uuid NOT NULL,
    association_id uuid NOT NULL,
    operator_terminal_grant_id uuid NOT NULL,
    management_permission_id uuid NOT NULL,
    customer_terminal_grant_id uuid NOT NULL,
    read_permission_id uuid NOT NULL,
    provisioning_transaction xid8 NOT NULL,
    CHECK (operator_id <> customer_id)
);
REVOKE ALL ON TABLE mvp_pilot_authority.approval FROM PUBLIC;
GRANT USAGE ON SCHEMA mvp_pilot_authority TO mega_record_audit_writer;
GRANT SELECT ON mvp_pilot_authority.approval TO mega_record_audit_writer;

DO $approve$
DECLARE
    approved_operator uuid;
    approved_customer uuid;
    approved_terminal uuid;
    operator_session uuid;
BEGIN
    SELECT "Id" INTO STRICT approved_operator FROM public."AspNetUsers"
    WHERE "UserName" = 'mvp-pilot-operator' AND "AccountKind" = 1 AND "IsActive";
    SELECT "Id" INTO STRICT approved_customer FROM public."AspNetUsers"
    WHERE "UserName" = 'mvp-pilot-tester' AND "AccountKind" = 2 AND "IsActive";
    SELECT "Id" INTO STRICT approved_terminal FROM maintenance."Terminals"
    WHERE "DisplayName" = 'Pilot Terminal A';
    IF approved_terminal <> 'df77bea1-47c0-4991-8b89-b4d6b6b8da68'
        OR NOT EXISTS (SELECT 1 FROM maintenance."Terminals"
                       WHERE "Id" = 'ea8b28b8-880e-4ce1-ab59-99e2ee7ec74f' AND "DisplayName" = 'Pilot Terminal B')
        OR EXISTS (SELECT 1 FROM maintenance."Organizations" WHERE "DisplayName" = U&'MEGA Pilot M\00FC\015Fteri A')
        OR EXISTS (SELECT 1 FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId" = approved_customer) THEN
        RAISE EXCEPTION 'Approved pilot records do not match the expected starting state.' USING ERRCODE = '42501';
    END IF;
    SELECT "Id" INTO STRICT operator_session FROM public."UserSessions"
    WHERE "UserId" = approved_operator AND "RevokedAtUtc" IS NULL
        AND "IdleExpiresAtUtc" > clock_timestamp() AND "AbsoluteExpiresAtUtc" > clock_timestamp();
    PERFORM maintenance.record_audit_begin_actor(approved_operator, operator_session);
    INSERT INTO mvp_pilot_authority.approval (
        operator_id, customer_id, terminal_id, organization_id, association_id, operator_terminal_grant_id,
        management_permission_id, customer_terminal_grant_id, read_permission_id, provisioning_transaction
    ) VALUES (
        approved_operator, approved_customer, approved_terminal, gen_random_uuid(), gen_random_uuid(),
        gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), pg_current_xact_id()
    );
    INSERT INTO maintenance."Organizations" ("Id", "DisplayName", "CreatedAtUtc")
    SELECT organization_id, U&'MEGA Pilot M\00FC\015Fteri A', statement_timestamp() FROM mvp_pilot_authority.approval;
END;
$approve$;

-- Retain the installed C1-A guard. Add two exact root cases and restrict use of this management source.
DO $install_guard$
DECLARE
    guard_oid oid := 'maintenance.authority_write_guard()'::regprocedure;
    definition text;
    denial constant text := 'RAISE EXCEPTION ''Operator bootstrap is not implemented or enabled in C1-A.'' USING ERRCODE=''42501'';';
    terminal_root constant text := $root$
        IF NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.approval a
            WHERE a.provisioning_transaction = pg_current_xact_id()
                AND a.operator_id = proof."ActorAccountId" AND a.operator_id = NEW."AccountId"
                AND a.operator_terminal_grant_id = NEW."Id" AND a.terminal_id = NEW."TerminalId"
                AND a.organization_id = NEW."OrganizationId" AND a.association_id = NEW."AssociationId"
                AND NEW."AccountKind" = 1 AND NEW."RoleCode" = 3 AND NEW."ScopeKind" = 2 AND NEW."AccessMode" = 1
                AND NEW."ValidUntilUtc" IS NULL AND NEW."AuthoritySourcePermissionGrantId" IS NULL
                AND association."ValidFromUtc" <= observed AND association."ValidUntilUtc" IS NULL) THEN
            RAISE EXCEPTION 'Terminal management bootstrap is outside its approved pilot scope.' USING ERRCODE = '42501';
        END IF;
        NEW."SourceAuditEventId" := gen_random_uuid();
        RETURN NEW;
    $root$;
    permission_root constant text := $root$
        IF NOT EXISTS (SELECT 1 FROM mvp_pilot_authority.approval a
            WHERE a.provisioning_transaction = pg_current_xact_id()
                AND a.operator_id = proof."ActorAccountId" AND a.operator_id = parent."AccountId"
                AND a.operator_terminal_grant_id = parent."Id" AND a.management_permission_id = NEW."Id"
                AND parent."SourceKind" = 1 AND NEW."OperationKey" = 'personnel.authorization.manage'
                AND NEW."ResourceSelectorKind" = 1 AND NOT NEW."MayDelegate"
                AND NEW."ValidUntilUtc" IS NULL AND NEW."SourcePermissionGrantId" IS NULL
                AND NEW."DelegationAuthorityPermissionGrantId" IS NULL) THEN
            RAISE EXCEPTION 'Management permission bootstrap is outside its approved pilot scope.' USING ERRCODE = '42501';
        END IF;
        NEW."GrantAuditEventId" := gen_random_uuid();
        RETURN NEW;
    $root$;
    terminal_source_query constant text := 'SELECT * INTO source FROM maintenance."AccountPermissionGrants" WHERE "Id"=NEW."AuthoritySourcePermissionGrantId" FOR SHARE;';
    permission_source_query constant text := 'SELECT * INTO source FROM maintenance."AccountPermissionGrants" WHERE "Id"=NEW."SourcePermissionGrantId" FOR SHARE;';
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_proc WHERE oid = guard_oid
        AND proowner = 'mega_record_audit_writer'::regrole AND NOT prosecdef
        AND md5(btrim(regexp_replace(prosrc, '[[:space:]]+', ' ', 'g'))) = '49d2f8952df2e1e9c35695a9b695b5f7') THEN
        RAISE EXCEPTION 'Installed C1-A authority guard differs from the approved baseline.' USING ERRCODE = '42501';
    END IF;
    definition := pg_get_functiondef(guard_oid);
    definition := regexp_replace(definition, denial, terminal_root);
    definition := regexp_replace(definition, denial, permission_root);
    definition := replace(definition, terminal_source_query, $restrict$
        IF EXISTS (SELECT 1 FROM mvp_pilot_authority.approval a
            WHERE a.management_permission_id = NEW."AuthoritySourcePermissionGrantId"
                AND (a.provisioning_transaction <> pg_current_xact_id() OR a.customer_terminal_grant_id <> NEW."Id"
                    OR a.customer_id <> NEW."AccountId" OR NEW."RoleCode" <> 2 OR NEW."SourceKind" <> 2)) THEN
            RAISE EXCEPTION 'Pilot management only authorizes the approved customer terminal grant.' USING ERRCODE = '42501';
        END IF;
    $restrict$ || terminal_source_query);
    definition := replace(definition, permission_source_query, $restrict$
        IF EXISTS (SELECT 1 FROM mvp_pilot_authority.approval a
            WHERE (a.management_permission_id = NEW."SourcePermissionGrantId"
                OR a.management_permission_id = NEW."DelegationAuthorityPermissionGrantId")
                AND (a.provisioning_transaction <> pg_current_xact_id() OR a.read_permission_id <> NEW."Id"
                    OR a.customer_terminal_grant_id <> NEW."TerminalGrantId" OR NEW."AssignmentKind" <> 2
                    OR NEW."OperationKey" <> 'customer.inventory.read' OR NEW."ResourceSelectorKind" <> 2
                    OR NEW."ResourceKind" IS DISTINCT FROM 1 OR NEW."ResourceId" IS DISTINCT FROM a.terminal_id
                    OR NEW."MayDelegate")) THEN
            RAISE EXCEPTION 'Pilot management only authorizes the approved terminal record read.' USING ERRCODE = '42501';
        END IF;
    $restrict$ || permission_source_query);
    IF strpos(definition, denial) > 0
        OR strpos(definition, terminal_root) = 0 OR strpos(definition, permission_root) = 0
        OR strpos(definition, 'Pilot management only authorizes the approved customer terminal grant.') = 0
        OR strpos(definition, 'Pilot management only authorizes the approved terminal record read.') = 0 THEN
        RAISE EXCEPTION 'The scoped C1-A guard additions did not match.' USING ERRCODE = '42501';
    END IF;
    EXECUTE definition;
END;
$install_guard$;

SET LOCAL ROLE mega_record_audit_writer;
INSERT INTO maintenance."OrganizationTerminalAssociations" ("Id", "OrganizationId", "TerminalId")
SELECT association_id, organization_id, terminal_id FROM mvp_pilot_authority.approval;

INSERT INTO maintenance."AccountOrganizationMemberships" ("AccountId", "OrganizationId")
SELECT customer_id, organization_id FROM mvp_pilot_authority.approval;

INSERT INTO maintenance."AccountTerminalGrants" (
    "Id", "AccountId", "AccountKind", "RoleCode", "ScopeKind", "TerminalId", "OrganizationId", "AssociationId", "AccessMode", "SourceKind"
)
SELECT operator_terminal_grant_id, operator_id, 1, 3, 2, terminal_id, organization_id, association_id, 1, 1
FROM mvp_pilot_authority.approval;

INSERT INTO maintenance."AccountPermissionGrants" (
    "Id", "TerminalGrantId", "OperationKey", "ResourceSelectorKind", "MayDelegate", "AssignmentKind"
)
SELECT management_permission_id, operator_terminal_grant_id, 'personnel.authorization.manage', 1, false, 1
FROM mvp_pilot_authority.approval;

INSERT INTO maintenance."AccountTerminalGrants" (
    "Id", "AccountId", "AccountKind", "RoleCode", "ScopeKind", "TerminalId", "OrganizationId", "AssociationId",
    "AccessMode", "SourceKind", "AuthoritySourcePermissionGrantId"
)
SELECT customer_terminal_grant_id, customer_id, 2, 2, 2, terminal_id, organization_id, association_id, 1, 2, management_permission_id
FROM mvp_pilot_authority.approval;

INSERT INTO maintenance."AccountPermissionGrants" (
    "Id", "TerminalGrantId", "OperationKey", "ResourceSelectorKind", "ResourceKind", "ResourceId",
    "MayDelegate", "AssignmentKind", "SourcePermissionGrantId"
)
SELECT read_permission_id, customer_terminal_grant_id, 'customer.inventory.read', 2, 1, terminal_id, false, 2, management_permission_id
FROM mvp_pilot_authority.approval;

RESET ROLE;
SET CONSTRAINTS ALL IMMEDIATE;

DO $verify$
DECLARE
    a mvp_pilot_authority.approval%ROWTYPE;
    proof maintenance."AuditEvents"%ROWTYPE;
BEGIN
    SELECT * INTO STRICT a FROM mvp_pilot_authority.approval;
    proof := maintenance.record_audit_assert_actor();
    IF proof."ActorAccountId" <> a.operator_id OR NOT EXISTS (
        SELECT 1 FROM maintenance."AccountOrganizationMemberships" m
        JOIN maintenance."Organizations" o ON o."Id" = m."OrganizationId"
        JOIN maintenance."OrganizationTerminalAssociations" t ON t."OrganizationId" = o."Id"
        WHERE m."AccountId" = a.customer_id AND m."RevokedAtUtc" IS NULL
            AND o."Id" = a.organization_id AND o."DisplayName" = U&'MEGA Pilot M\00FC\015Fteri A'
            AND t."Id" = a.association_id AND t."TerminalId" = a.terminal_id
            AND t."ValidFromUtc" <= clock_timestamp() AND t."ValidUntilUtc" IS NULL
    ) OR NOT EXISTS (
        SELECT 1 FROM maintenance."AccountTerminalGrants" g
        JOIN maintenance."AccountPermissionGrants" p ON p."TerminalGrantId" = g."Id"
        WHERE g."Id" = a.customer_terminal_grant_id AND g."AccountId" = a.customer_id
            AND g."RoleCode" = 2 AND g."TerminalId" = a.terminal_id
            AND p."Id" = a.read_permission_id AND p."OperationKey" = 'customer.inventory.read'
            AND p."ResourceSelectorKind" = 2 AND p."ResourceKind" = 1 AND p."ResourceId" = a.terminal_id
            AND NOT p."MayDelegate" AND p."SourcePermissionGrantId" = a.management_permission_id
            AND maintenance.authority_permission_live(p."Id")
    ) OR NOT maintenance.authority_permission_live(a.management_permission_id)
        OR (SELECT count(*) FROM maintenance."AccountTerminalGrants") <> 2
        OR (SELECT count(*) FROM maintenance."AccountPermissionGrants") <> 2
        OR (SELECT array_agg("EventKind" ORDER BY "EventKind") FROM maintenance."AuditEvents"
            WHERE "DatabaseTransactionId" = a.provisioning_transaction AND "ActorAccountId" = a.operator_id
                AND "CorrelationId" = proof."CorrelationId") IS DISTINCT FROM ARRAY[1, 2, 3, 10, 10, 12, 12, 15, 15]
        OR has_table_privilege('mega_app_runtime', 'maintenance."Terminals"', 'SELECT')
        OR has_schema_privilege('mega_app_runtime', 'mvp_pilot_authority', 'USAGE') THEN
        RAISE EXCEPTION 'Pilot terminal scope, audit, or privileges failed verification.' USING ERRCODE = '42501';
    END IF;
END;
$verify$;
COMMIT;
