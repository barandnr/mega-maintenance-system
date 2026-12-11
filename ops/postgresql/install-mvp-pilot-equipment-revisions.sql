-- Apply on the offline approved pilot with a live A2 session for the existing pilot operator.
BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '20s';

DO $target$
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR current_user<>'mega_pilot_admin' OR current_user<>session_user
        OR inet_server_addr() IS NOT NULL OR inet_client_addr() IS NOT NULL OR pg_is_in_recovery()
        OR current_setting('session_replication_role')<>'origin'
        OR (SELECT system_identifier FROM pg_control_system())<>7717653298606258208
        OR NOT EXISTS (SELECT 1 FROM mvp_pilot_migrations.history WHERE migration_id='pilot-d33-registration-locations-v1')
        OR NOT EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid='maintenance."PhysicalAssets"'::regclass
            AND tgname='physical_assets_immutable' AND tgenabled IN ('O','A'))
        OR pg_has_role('mega_app_runtime','mega_mvp_equipment_executor','MEMBER')
        OR pg_has_role('mega_app_runtime','mega_mvp_terminal_reader','MEMBER') THEN
        RAISE EXCEPTION 'The approved pilot and its existing protections are required.' USING ERRCODE='42501';
    END IF;
END;
$target$;

CREATE SCHEMA mvp_equipment_revision;
REVOKE ALL ON SCHEMA mvp_equipment_revision FROM PUBLIC;
GRANT USAGE ON SCHEMA mvp_equipment_revision TO mega_app_runtime,mega_mvp_equipment_executor,mega_mvp_terminal_reader;

-- The existing inventory evidence is retained for customer reads. Staff access and metadata
-- changes bind their own evidence to A2's existing same-transaction actor audit.
CREATE TABLE mvp_equipment_revision.access_audit (
    id uuid PRIMARY KEY,
    actor_event_id uuid NOT NULL UNIQUE REFERENCES maintenance."AuditEvents" ("Id"),
    actor_id uuid NOT NULL REFERENCES public."AspNetUsers" ("Id"),
    transaction_id xid8 NOT NULL UNIQUE,
    asset_id uuid NOT NULL REFERENCES maintenance."PhysicalAssets" ("Id"),
    terminal_id uuid NOT NULL REFERENCES maintenance."Terminals" ("Id"),
    operation text NOT NULL CHECK (operation IN ('grant','read','revise')),
    revision integer,
    changed_fields text[] NOT NULL DEFAULT '{}',
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CHECK ((operation='grant' AND revision IS NULL AND cardinality(changed_fields)=0)
        OR (operation='read' AND revision IS NOT NULL AND revision>=0 AND cardinality(changed_fields)=0)
        OR (operation='revise' AND revision IS NOT NULL AND revision>0 AND cardinality(changed_fields) BETWEEN 1 AND 4
            AND array_position(changed_fields,NULL) IS NULL
            AND changed_fields <@ ARRAY['displayName','manufacturer','model','serialNumber']))
);

CREATE TABLE mvp_equipment_revision.editor_grant (
    asset_id uuid PRIMARY KEY REFERENCES maintenance."PhysicalAssets" ("Id"),
    account_id uuid NOT NULL REFERENCES public."AspNetUsers" ("Id"),
    terminal_id uuid NOT NULL REFERENCES maintenance."Terminals" ("Id"),
    installation_id uuid NOT NULL REFERENCES maintenance."AssetInstallations" ("Id"),
    terminal_grant_id uuid NOT NULL REFERENCES maintenance."AccountTerminalGrants" ("Id"),
    source_permission_id uuid NOT NULL REFERENCES maintenance."AccountPermissionGrants" ("Id"),
    grant_audit_id uuid NOT NULL UNIQUE REFERENCES mvp_equipment_revision.access_audit (id),
    allow_read boolean NOT NULL,
    allow_revision boolean NOT NULL,
    CHECK (NOT allow_revision OR allow_read)
);

CREATE FUNCTION mvp_equipment_revision.nonblank(p_value text) RETURNS boolean
LANGUAGE sql IMMUTABLE STRICT SET search_path=pg_catalog,pg_temp AS $check$
    SELECT length(btrim(p_value,U&'\0009\000A\000B\000C\000D\0020\0085\00A0\1680\2000\2001\2002\2003\2004\2005\2006\2007\2008\2009\200A\2028\2029\202F\205F\3000'))>0;
$check$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.nonblank(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION mvp_equipment_revision.nonblank(text) TO mega_mvp_equipment_executor;

CREATE TABLE mvp_equipment_revision.revisions (
    asset_id uuid NOT NULL REFERENCES maintenance."PhysicalAssets" ("Id"),
    revision integer NOT NULL CHECK (revision>0),
    audit_id uuid NOT NULL UNIQUE REFERENCES mvp_equipment_revision.access_audit (id) DEFERRABLE INITIALLY DEFERRED,
    display_name text NOT NULL CHECK (mvp_equipment_revision.nonblank(display_name)),
    manufacturer text CHECK (mvp_equipment_revision.nonblank(manufacturer)),
    model text CHECK (mvp_equipment_revision.nonblank(model)),
    serial_number text,
    serial_presence smallint NOT NULL CHECK (serial_presence IN (0,1,2)),
    CHECK ((serial_presence=1 AND serial_number IS NOT NULL AND mvp_equipment_revision.nonblank(serial_number))
        OR (serial_presence IN (0,2) AND serial_number IS NULL)),
    PRIMARY KEY (asset_id, revision)
);

CREATE FUNCTION mvp_equipment_revision.reject_mutation() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $guard$
BEGIN
    RAISE EXCEPTION 'Pilot equipment revision evidence is append-only.' USING ERRCODE='42501';
END;
$guard$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.reject_mutation() FROM PUBLIC;
CREATE TRIGGER access_audit_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_equipment_revision.access_audit
    FOR EACH STATEMENT EXECUTE FUNCTION mvp_equipment_revision.reject_mutation();
CREATE TRIGGER editor_grant_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_equipment_revision.editor_grant
    FOR EACH STATEMENT EXECUTE FUNCTION mvp_equipment_revision.reject_mutation();
CREATE TRIGGER equipment_revision_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON mvp_equipment_revision.revisions
    FOR EACH STATEMENT EXECUTE FUNCTION mvp_equipment_revision.reject_mutation();
ALTER TABLE mvp_equipment_revision.access_audit ENABLE ALWAYS TRIGGER access_audit_immutable;
ALTER TABLE mvp_equipment_revision.editor_grant ENABLE ALWAYS TRIGGER editor_grant_immutable;
ALTER TABLE mvp_equipment_revision.revisions ENABLE ALWAYS TRIGGER equipment_revision_immutable;

-- Capture the trusted actor and clock from the active audit proof, never from the request.
CREATE FUNCTION mvp_equipment_revision.bind_audit_actor() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $audit$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
BEGIN
    IF NOT ((NEW.operation='grant' AND current_user=session_user AND current_user='mega_pilot_admin')
        OR (NEW.operation='read' AND current_user='mega_mvp_terminal_reader')
        OR (NEW.operation='revise' AND current_user='mega_mvp_equipment_executor')) THEN
        RAISE EXCEPTION 'Invalid pilot equipment audit writer.' USING ERRCODE='42501';
    END IF;
    proof:=maintenance.record_audit_assert_actor();
    NEW.actor_event_id:=proof."Id";
    NEW.actor_id:=proof."ActorAccountId";
    NEW.transaction_id:=proof."DatabaseTransactionId";
    NEW.recorded_at:=clock_timestamp();
    IF NEW.operation='revise' AND NOT EXISTS (
        SELECT 1 FROM mvp_equipment_revision.revisions r
        WHERE r.asset_id=NEW.asset_id AND r.revision=NEW.revision AND r.audit_id=NEW.id
    ) THEN
        RAISE EXCEPTION 'Revision audit must identify its exact revision.' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END;
$audit$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.bind_audit_actor() FROM PUBLIC;
CREATE TRIGGER equipment_revision_audit_actor BEFORE INSERT ON mvp_equipment_revision.access_audit
    FOR EACH ROW EXECUTE FUNCTION mvp_equipment_revision.bind_audit_actor();
ALTER TABLE mvp_equipment_revision.access_audit ENABLE ALWAYS TRIGGER equipment_revision_audit_actor;

GRANT SELECT ON mvp_equipment_revision.editor_grant TO mega_mvp_equipment_executor;
GRANT SELECT,INSERT ON mvp_equipment_revision.revisions TO mega_mvp_equipment_executor;
GRANT SELECT (asset_id,revision,display_name,manufacturer,model,serial_number,serial_presence)
    ON mvp_equipment_revision.revisions TO mega_mvp_terminal_reader;
GRANT INSERT (id,asset_id,terminal_id,operation,revision,changed_fields)
    ON mvp_equipment_revision.access_audit TO mega_mvp_equipment_executor;
GRANT INSERT (id,asset_id,terminal_id,operation,revision)
    ON mvp_equipment_revision.access_audit TO mega_mvp_terminal_reader;
GRANT SELECT ("AssociationId","OrganizationId","ScopeKind","RevokedAtUtc","ValidFromUtc","ValidUntilUtc")
    ON maintenance."AccountTerminalGrants" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","TerminalId","OrganizationId","ValidFromUtc","ValidUntilUtc")
    ON maintenance."OrganizationTerminalAssociations" TO mega_mvp_equipment_executor;
GRANT SELECT ("SerialNumberPresence") ON maintenance."PhysicalAssets" TO mega_mvp_terminal_reader;

CREATE FUNCTION mvp_equipment_revision.editor_scope(p_account uuid, p_terminal uuid)
RETURNS TABLE(asset_id uuid, location_id uuid, organization_id uuid, can_edit boolean)
LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $scope$
    SELECT e.asset_id, i."LocationId", g."OrganizationId", e.allow_revision
    FROM mvp_equipment_revision.editor_grant e
    JOIN maintenance."AccountTerminalGrants" g ON g."Id"=e.terminal_grant_id
    JOIN maintenance."OrganizationTerminalAssociations" a ON a."Id"=g."AssociationId"
    JOIN maintenance."AssetInstallations" i ON i."Id"=e.installation_id
    WHERE e.account_id=p_account AND e.terminal_id=p_terminal AND e.allow_read
        AND g."AccountId"=e.account_id AND g."TerminalId"=e.terminal_id AND g."ScopeKind"=2
        AND g."AccountKind"=1 AND g."RoleCode"=5 AND g."AccessMode"=1 AND g."RevokedAtUtc" IS NULL
        AND g."ValidFromUtc"<=clock_timestamp() AND (g."ValidUntilUtc" IS NULL OR g."ValidUntilUtc">clock_timestamp())
        AND a."TerminalId"=e.terminal_id AND a."OrganizationId"=g."OrganizationId"
        AND a."ValidFromUtc"<=clock_timestamp() AND (a."ValidUntilUtc" IS NULL OR a."ValidUntilUtc">clock_timestamp())
        AND i."AssetId"=e.asset_id AND i."TerminalId"=e.terminal_id AND i."ClosedRecordedAtUtc" IS NULL
        AND maintenance.authority_permission_live(e.source_permission_id);
$scope$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.editor_scope(uuid,uuid) FROM PUBLIC;
ALTER FUNCTION mvp_equipment_revision.editor_scope(uuid,uuid) OWNER TO mega_mvp_equipment_executor;
GRANT EXECUTE ON FUNCTION mvp_equipment_revision.editor_scope(uuid,uuid) TO mega_mvp_terminal_reader;

CREATE FUNCTION mvp_equipment_revision.revise(p_account uuid,p_session uuid,p_terminal uuid,p_asset uuid,
    p_expected integer,p_name text,p_manufacturer text,p_model text,p_serial text,p_presence smallint)
RETURNS smallint
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $revise$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    previous record;
    changes text[]:=ARRAY[]::text[];
    audit_id uuid:=gen_random_uuid();
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR session_user<>'mega_app_runtime'
        OR current_setting('transaction_isolation')<>'read committed' THEN
        RAISE EXCEPTION 'Restricted pilot runtime and READ COMMITTED required.' USING ERRCODE='42501';
    END IF;
    IF p_expected IS NULL OR p_expected<0 OR p_name IS NULL OR p_presence IS NULL THEN
        RAISE EXCEPTION 'Invalid revision request.' USING ERRCODE='22023';
    END IF;

    -- Serializes both comparison and insert and keeps the same scope and A2 proof until commit.
    PERFORM pg_advisory_xact_lock(670218,1);
    PERFORM maintenance.record_audit_begin_actor(p_account,p_session);
    proof:=maintenance.record_audit_assert_actor();
    IF NOT EXISTS (SELECT 1 FROM mvp_equipment_revision.editor_scope(proof."ActorAccountId",p_terminal) s
        WHERE s.asset_id=p_asset AND s.can_edit) THEN
        RETURN 0;
    END IF;

    SELECT coalesce(r.revision,0) AS revision,coalesce(r.display_name,a."DisplayName") AS display_name,
        CASE WHEN r.revision IS NULL THEN a."Manufacturer" ELSE r.manufacturer END AS manufacturer,
        CASE WHEN r.revision IS NULL THEN a."Model" ELSE r.model END AS model,
        CASE WHEN r.revision IS NULL THEN a."SerialNumber" ELSE r.serial_number END AS serial_number,
        coalesce(r.serial_presence,a."SerialNumberPresence") AS serial_presence INTO STRICT previous
    FROM maintenance."PhysicalAssets" a
    LEFT JOIN LATERAL (
        SELECT x.* FROM mvp_equipment_revision.revisions x WHERE x.asset_id=a."Id" ORDER BY x.revision DESC LIMIT 1
    ) r ON true
    WHERE a."Id"=p_asset;
    IF previous.revision<>p_expected THEN
        RETURN 2;
    END IF;
    IF previous.display_name IS DISTINCT FROM p_name THEN changes:=array_append(changes,'displayName'); END IF;
    IF previous.manufacturer IS DISTINCT FROM p_manufacturer THEN changes:=array_append(changes,'manufacturer'); END IF;
    IF previous.model IS DISTINCT FROM p_model THEN changes:=array_append(changes,'model'); END IF;
    IF ROW(previous.serial_number,previous.serial_presence) IS DISTINCT FROM ROW(p_serial,p_presence) THEN
        changes:=array_append(changes,'serialNumber');
    END IF;
    IF cardinality(changes)=0 THEN
        RETURN 1;
    END IF;
    INSERT INTO mvp_equipment_revision.revisions
        (asset_id,revision,audit_id,display_name,manufacturer,model,serial_number,serial_presence)
    VALUES (p_asset,p_expected+1,audit_id,p_name,p_manufacturer,p_model,p_serial,p_presence);
    INSERT INTO mvp_equipment_revision.access_audit (id,asset_id,terminal_id,operation,revision,changed_fields)
    VALUES (audit_id,p_asset,p_terminal,'revise',p_expected+1,changes);
    RETURN 1;
END;
$revise$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.revise(uuid,uuid,uuid,uuid,integer,text,text,text,text,smallint) FROM PUBLIC;
ALTER FUNCTION mvp_equipment_revision.revise(uuid,uuid,uuid,uuid,integer,text,text,text,text,smallint)
    OWNER TO mega_mvp_equipment_executor;
GRANT EXECUTE ON FUNCTION mvp_equipment_revision.revise(uuid,uuid,uuid,uuid,integer,text,text,text,text,smallint)
    TO mega_app_runtime;

CREATE FUNCTION mvp_equipment_revision.read_equipment(p_account uuid,p_session uuid,p_terminal uuid,p_island uuid,p_asset uuid)
RETURNS jsonb
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
    staff record;
    payload jsonb;
    records jsonb;
    effective_revision integer;
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR session_user<>'mega_app_runtime'
        OR current_setting('transaction_isolation')<>'read committed' THEN
        RAISE EXCEPTION 'Restricted pilot runtime and READ COMMITTED required.' USING ERRCODE='42501';
    END IF;
    PERFORM pg_advisory_xact_lock_shared(670218,1);
    SELECT * INTO staff FROM mvp_equipment_revision.editor_scope(p_account,p_terminal);
    IF FOUND THEN
        PERFORM maintenance.record_audit_begin_actor(p_account,p_session);
        proof:=maintenance.record_audit_assert_actor();
        IF proof."ActorAccountId" IS DISTINCT FROM p_account OR (p_asset IS NOT NULL AND p_asset<>staff.asset_id)
            OR (p_island IS NOT NULL AND (p_island<>staff.location_id OR NOT EXISTS (
                SELECT 1 FROM mvp_pilot_authority.filling_islands f WHERE f.terminal_id=p_terminal AND f.location_id=p_island
            ))) THEN
            RETURN NULL;
        END IF;
        SELECT jsonb_build_object('terminal',jsonb_build_object('id',t."Id",'displayName',t."DisplayName"),
            'island',CASE WHEN p_island IS NOT NULL THEN jsonb_build_object('id',l."Id",'displayName',l."DisplayName") END,
            'equipment',jsonb_build_array(jsonb_build_object(
                'id',a."Id",'displayName',a."DisplayName",'manufacturer',a."Manufacturer",'model',a."Model",
                'serialNumber',a."SerialNumber",'location',jsonb_build_object(
                    'id',l."Id",'displayName',l."DisplayName",'isFillingIsland',f.location_id IS NOT NULL))))
        INTO STRICT payload
        FROM maintenance."Terminals" t
        JOIN maintenance."Locations" l ON l."TerminalId"=t."Id" AND l."Id"=staff.location_id
        JOIN maintenance."PhysicalAssets" a ON a."Id"=staff.asset_id
        LEFT JOIN mvp_pilot_authority.filling_islands f ON f.terminal_id=t."Id" AND f.location_id=l."Id"
        WHERE t."Id"=p_terminal;
    ELSE
        -- Preserve the original authorization, result boundary and audit for all customer reads.
        payload:=mvp_terminal_read.read_equipment(p_account,p_session,p_terminal,p_island,p_asset);
        IF payload IS NULL THEN
            RETURN NULL;
        END IF;
    END IF;

    SELECT coalesce(jsonb_agg(current_record ORDER BY current_record->>'displayName',current_record->>'id'),'[]'::jsonb)
        INTO records
    FROM (
        SELECT original.item || CASE WHEN r.revision IS NULL THEN '{}'::jsonb ELSE
            jsonb_build_object('displayName',r.display_name,'manufacturer',r.manufacturer,'model',r.model,
                'serialNumber',r.serial_number) END
            || jsonb_build_object('revision',coalesce(r.revision,0),
                'canEdit',coalesce(staff.can_edit,false) AND p_asset IS NOT NULL,
                'serialNumberPresence',CASE coalesce(r.serial_presence,a."SerialNumberPresence")
                    WHEN 1 THEN 'Provided' WHEN 2 THEN 'Absent' ELSE 'Unknown' END) AS current_record
        FROM jsonb_array_elements(payload->'equipment') original(item)
        JOIN maintenance."PhysicalAssets" a ON a."Id"=(original.item->>'id')::uuid
        LEFT JOIN LATERAL (
            SELECT x.revision,x.display_name,x.manufacturer,x.model,x.serial_number,x.serial_presence
            FROM mvp_equipment_revision.revisions x WHERE x.asset_id=a."Id" ORDER BY x.revision DESC LIMIT 1
        ) r ON true
    ) projected;
    IF staff.asset_id IS NOT NULL THEN
        effective_revision:=(records->0->>'revision')::integer;
        INSERT INTO mvp_equipment_revision.access_audit (id,asset_id,terminal_id,operation,revision)
        VALUES (gen_random_uuid(),staff.asset_id,p_terminal,'read',effective_revision);
    END IF;
    RETURN jsonb_set(payload,'{equipment}',records);
END;
$read$;
REVOKE ALL ON FUNCTION mvp_equipment_revision.read_equipment(uuid,uuid,uuid,uuid,uuid) FROM PUBLIC;
ALTER FUNCTION mvp_equipment_revision.read_equipment(uuid,uuid,uuid,uuid,uuid) OWNER TO mega_mvp_terminal_reader;
GRANT EXECUTE ON FUNCTION mvp_equipment_revision.read_equipment(uuid,uuid,uuid,uuid,uuid) TO mega_app_runtime;

DO $approve$
DECLARE
    pilot mvp_pilot_authority.approval%ROWTYPE;
    registration mvp_pilot_authority.equipment_registration%ROWTYPE;
    operator_session uuid;
    audit_id uuid:=gen_random_uuid();
    sample constant uuid:='17ec8679-1955-4ad2-b147-d27b6cdfe868';
    installation constant uuid:='38553e51-8ccb-4787-b4ab-1e9b437cd25f';
BEGIN
    PERFORM pg_advisory_xact_lock(670218,1);
    SELECT * INTO STRICT pilot FROM mvp_pilot_authority.approval;
    SELECT * INTO STRICT registration FROM mvp_pilot_authority.equipment_registration;
    IF registration.operator_id<>pilot.operator_id OR registration.terminal_id<>pilot.terminal_id
        OR pilot.terminal_id<>'df77bea1-47c0-4991-8b89-b4d6b6b8da68' OR registration.read_asset_id IS DISTINCT FROM sample
        OR NOT maintenance.authority_permission_live(pilot.management_permission_id)
        OR NOT EXISTS (SELECT 1 FROM public."AspNetUsers" u WHERE u."Id"=registration.registrar_id
            AND u."UserName"='mvp-pilot-equipment-registrar' AND u."AccountKind"=1 AND u."IsActive")
        OR NOT EXISTS (SELECT 1 FROM public."AspNetUsers" u WHERE u."Id"=pilot.operator_id
            AND u."UserName"='mvp-pilot-operator' AND u."AccountKind"=1 AND u."IsActive")
        OR NOT EXISTS (SELECT 1 FROM maintenance."EquipmentRegistrationCommands" c
            JOIN maintenance."AssetInstallations" i ON i."Id"=c."InstallationId" AND i."AssetId"=c."AssetId"
            WHERE c."AssetId"=sample AND c."InstallationId"=installation AND c."AccountId"=registration.registrar_id
                AND c."CompletedAtUtc" IS NOT NULL AND i."TerminalId"=pilot.terminal_id
                AND i."LocationId"=registration.location_id AND i."ClosedRecordedAtUtc" IS NULL) THEN
        RAISE EXCEPTION 'The exact pilot operator, editor and registered sample are required.' USING ERRCODE='42501';
    END IF;
    SELECT "Id" INTO STRICT operator_session FROM public."UserSessions" WHERE "UserId"=pilot.operator_id
        AND "RevokedAtUtc" IS NULL AND "IdleExpiresAtUtc">clock_timestamp() AND "AbsoluteExpiresAtUtc">clock_timestamp()
        ORDER BY "CreatedAtUtc" DESC LIMIT 1;
    PERFORM maintenance.record_audit_begin_actor(pilot.operator_id,operator_session);
    INSERT INTO mvp_equipment_revision.access_audit(id,asset_id,terminal_id,operation)
    VALUES (audit_id,sample,pilot.terminal_id,'grant');
    INSERT INTO mvp_equipment_revision.editor_grant
        (asset_id,account_id,terminal_id,installation_id,terminal_grant_id,source_permission_id,grant_audit_id,allow_read,allow_revision)
    VALUES (sample,registration.registrar_id,pilot.terminal_id,installation,registration.registrar_grant_id,
        pilot.management_permission_id,audit_id,true,true);
END;
$approve$;

SET CONSTRAINTS ALL IMMEDIATE;
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-step7-equipment-revisions-v1');
COMMIT;
