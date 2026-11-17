namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddLocationHistory
{
    private static readonly string[] ChangeSetColumns = ["TerminalId", "TreeVersion"];
    private static readonly string[] RevisionColumns = ["TerminalId", "LocationId", "RevisionNumber"];
    private static readonly string[] LocationColumns = ["TerminalId", "Id"];
    private static readonly string[] TransactionColumns = ["TerminalId", "RecordingGenerationId", "DatabaseTransactionId"];
    private static readonly string[] PreviousColumns = ["TerminalId", "LocationId", "PreviousRevisionNumber"];
    private static readonly string[] TimelineColumns = ["TerminalId", "LocationId", "TreeVersion", "RevisionNumber"];
    private static readonly bool[] TimelineDescending = [false, false, true, true];
    private static readonly string[] ParentColumns = ["TerminalId", "ParentId"];
    private static readonly string[] CaptureColumns = ["TerminalId", "TreeVersion", "CaptureOrdinal", "LocationId"];
    private const string HistoryPreflight = """
        DO $history$
        BEGIN
            IF NOT EXISTS (
                SELECT 1 FROM pg_catalog.pg_roles
                WHERE rolname = 'mega_location_history_writer'
                  AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                  AND NOT rolreplication AND NOT rolbypassrls AND NOT rolinherit
            ) THEN
                RAISE EXCEPTION USING ERRCODE = '42501',
                    MESSAGE = 'Prepare the restricted NOLOGIN location history owner before this migration.';
            END IF;
            IF NOT pg_catalog.pg_has_role(current_user, 'mega_location_history_writer', 'SET') THEN
                RAISE EXCEPTION USING ERRCODE = '42501',
                    MESSAGE = 'The migration principal requires SET ROLE to the location history owner.';
            END IF;
            IF current_user = 'mega_location_history_writer'
               OR EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles r ON r.oid=m.member
                         WHERE r.rolname='mega_location_history_writer')
               OR pg_catalog.has_schema_privilege('mega_location_history_writer','maintenance','CREATE')
               OR pg_catalog.has_table_privilege('mega_location_history_writer','maintenance."Locations"','INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER') THEN
                RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='The location history owner has unexpected authority.';
            END IF;
        END;
        $history$;
        LOCK TABLE maintenance."Locations", maintenance."Terminals" IN SHARE ROW EXCLUSIVE MODE;
        """;

    private const string HistoryCapture = """
        -- No cluster roles are created here. Ownership transfer needs CREATE temporarily.
        GRANT USAGE, CREATE ON SCHEMA maintenance TO mega_location_history_writer;
        GRANT SELECT ON maintenance."Locations", maintenance."TerminalLocationHistoryHeads",
            maintenance."LocationChangeSets", maintenance."LocationRevisions" TO mega_location_history_writer;
        GRANT INSERT ON maintenance."TerminalLocationHistoryHeads", maintenance."LocationChangeSets",
            maintenance."LocationRevisions" TO mega_location_history_writer;
        GRANT UPDATE ("LastTreeVersion") ON maintenance."TerminalLocationHistoryHeads" TO mega_location_history_writer;
        REVOKE ALL ON maintenance."TerminalLocationHistoryHeads", maintenance."LocationChangeSets",
            maintenance."LocationRevisions" FROM PUBLIC;

        -- A single locked observation; CreatedAtUtc is deliberately not treated as history start.
        INSERT INTO maintenance."TerminalLocationHistoryHeads" ("TerminalId","LastTreeVersion","RecordingGenerationId")
        SELECT "Id", 1, pg_catalog.gen_random_uuid() FROM maintenance."Terminals";
        INSERT INTO maintenance."LocationChangeSets"
            ("TerminalId","TreeVersion","RecordingGenerationId","DatabaseTransactionId","FirstRecordedAtUtc","OriginKind")
        SELECT "TerminalId",1,"RecordingGenerationId",pg_catalog.pg_current_xact_id(),pg_catalog.statement_timestamp(),1
        FROM maintenance."TerminalLocationHistoryHeads";
        INSERT INTO maintenance."LocationRevisions"
            ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
             "DisplayName","ParentId","RecordedAtUtc","ChangeKind","ActorUserId","EffectiveAtUtc")
        SELECT l."TerminalId",l."Id",1,NULL,1,1,l."DisplayName",l."ParentId",c."FirstRecordedAtUtc",1,NULL,NULL
        FROM maintenance."Locations" l JOIN maintenance."LocationChangeSets" c ON c."TerminalId"=l."TerminalId";

        CREATE FUNCTION maintenance.location_history_group(p_terminal uuid)
        RETURNS TABLE(tree_version bigint, capture_ordinal bigint)
        LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $history$
        DECLARE generation uuid; selected_version bigint;
        BEGIN
            IF pg_catalog.current_setting('transaction_isolation') <> 'serializable' THEN
                RAISE EXCEPTION USING ERRCODE='25000', MESSAGE='Location history requires a serializable transaction.';
            END IF;
            INSERT INTO maintenance."TerminalLocationHistoryHeads" ("TerminalId","LastTreeVersion","RecordingGenerationId")
                VALUES (p_terminal,0,pg_catalog.gen_random_uuid()) ON CONFLICT ("TerminalId") DO NOTHING;
            SELECT h."RecordingGenerationId" INTO STRICT generation
                FROM maintenance."TerminalLocationHistoryHeads" h WHERE h."TerminalId"=p_terminal FOR UPDATE;
            SELECT c."TreeVersion" INTO selected_version FROM maintenance."LocationChangeSets" c
                WHERE c."TerminalId"=p_terminal AND c."RecordingGenerationId"=generation
                  AND c."DatabaseTransactionId"=pg_catalog.pg_current_xact_id();
            IF selected_version IS NULL THEN
                UPDATE maintenance."TerminalLocationHistoryHeads" h SET "LastTreeVersion"=h."LastTreeVersion"+1
                    WHERE h."TerminalId"=p_terminal RETURNING h."LastTreeVersion" INTO selected_version;
                INSERT INTO maintenance."LocationChangeSets"
                    ("TerminalId","TreeVersion","RecordingGenerationId","DatabaseTransactionId","FirstRecordedAtUtc","OriginKind")
                    VALUES(p_terminal,selected_version,generation,pg_catalog.pg_current_xact_id(),pg_catalog.clock_timestamp(),2);
            END IF;
            RETURN QUERY SELECT selected_version,COALESCE(MAX(r."CaptureOrdinal"),0)+1
                FROM maintenance."LocationRevisions" r WHERE r."TerminalId"=p_terminal AND r."TreeVersion"=selected_version;
        END;
        $history$;

        CREATE FUNCTION maintenance.location_history_insert() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $history$
        DECLARE terminal uuid; version bigint; ordinal bigint; recorded timestamptz;
        BEGIN
            IF TG_RELID <> 'maintenance."Locations"'::regclass OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'STATEMENT' THEN
                RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Invalid location history trigger context.';
            END IF;
            FOR terminal IN SELECT DISTINCT n."TerminalId" FROM history_new_rows n ORDER BY n."TerminalId" LOOP
                IF NOT EXISTS(SELECT 1 FROM maintenance."TerminalLocationHistoryHeads" h WHERE h."TerminalId"=terminal)
                   AND EXISTS(SELECT 1 FROM maintenance."Locations" l WHERE l."TerminalId"=terminal
                       AND NOT EXISTS(SELECT 1 FROM history_new_rows n WHERE n."Id"=l."Id" AND n."TerminalId"=terminal)) THEN
                    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Location history baseline is missing.';
                END IF;
                SELECT g.tree_version,g.capture_ordinal INTO STRICT version,ordinal
                    FROM maintenance.location_history_group(terminal) g;
                recorded := pg_catalog.clock_timestamp();
                INSERT INTO maintenance."LocationRevisions"
                    ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
                     "DisplayName","ParentId","RecordedAtUtc","ChangeKind","ActorUserId","EffectiveAtUtc")
                SELECT n."TerminalId",n."Id",1,NULL,version,ordinal,n."DisplayName",n."ParentId",recorded,2,NULL,NULL
                    FROM history_new_rows n WHERE n."TerminalId"=terminal;
            END LOOP;
            RETURN NULL;
        END;
        $history$;

        CREATE FUNCTION maintenance.location_history_update() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $history$
        DECLARE terminal uuid; version bigint; ordinal bigint; recorded timestamptz;
        BEGIN
            IF TG_RELID <> 'maintenance."Locations"'::regclass OR TG_OP <> 'UPDATE' OR TG_LEVEL <> 'STATEMENT' THEN
                RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Invalid location history trigger context.';
            END IF;
            FOR terminal IN
                SELECT DISTINCT n."TerminalId" FROM history_new_rows n JOIN history_old_rows o
                    ON n."Id"=o."Id" AND n."TerminalId"=o."TerminalId"
                WHERE n."DisplayName" IS DISTINCT FROM o."DisplayName" OR n."ParentId" IS DISTINCT FROM o."ParentId"
                ORDER BY n."TerminalId"
            LOOP
                IF NOT EXISTS(SELECT 1 FROM maintenance."TerminalLocationHistoryHeads" h WHERE h."TerminalId"=terminal) THEN
                    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Location history baseline is missing.';
                END IF;
                SELECT g.tree_version,g.capture_ordinal INTO STRICT version,ordinal
                    FROM maintenance.location_history_group(terminal) g;
                IF EXISTS(
                    SELECT 1 FROM history_new_rows n JOIN history_old_rows o
                        ON n."Id"=o."Id" AND n."TerminalId"=o."TerminalId"
                    LEFT JOIN LATERAL (
                        SELECT r."DisplayName",r."ParentId" FROM maintenance."LocationRevisions" r
                        WHERE r."TerminalId"=n."TerminalId" AND r."LocationId"=n."Id"
                        ORDER BY r."RevisionNumber" DESC LIMIT 1
                    ) previous ON true
                    WHERE n."TerminalId"=terminal
                      AND (n."DisplayName" IS DISTINCT FROM o."DisplayName" OR n."ParentId" IS DISTINCT FROM o."ParentId")
                      AND (previous."DisplayName" IS NULL OR previous."DisplayName" IS DISTINCT FROM o."DisplayName"
                           OR previous."ParentId" IS DISTINCT FROM o."ParentId")
                ) THEN
                    RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Location history does not match the previous state.';
                END IF;
                recorded := pg_catalog.clock_timestamp();
                INSERT INTO maintenance."LocationRevisions"
                    ("TerminalId","LocationId","RevisionNumber","PreviousRevisionNumber","TreeVersion","CaptureOrdinal",
                     "DisplayName","ParentId","RecordedAtUtc","ChangeKind","ActorUserId","EffectiveAtUtc")
                SELECT n."TerminalId",n."Id",previous."RevisionNumber"+1,previous."RevisionNumber",version,ordinal,
                    n."DisplayName",n."ParentId",recorded,
                    CASE WHEN n."DisplayName" IS DISTINCT FROM o."DisplayName" AND n."ParentId" IS DISTINCT FROM o."ParentId" THEN 5
                         WHEN n."DisplayName" IS DISTINCT FROM o."DisplayName" THEN 3 ELSE 4 END,NULL,NULL
                FROM history_new_rows n JOIN history_old_rows o ON n."Id"=o."Id" AND n."TerminalId"=o."TerminalId"
                CROSS JOIN LATERAL (
                    SELECT r."RevisionNumber" FROM maintenance."LocationRevisions" r
                    WHERE r."TerminalId"=n."TerminalId" AND r."LocationId"=n."Id" ORDER BY r."RevisionNumber" DESC LIMIT 1
                ) previous
                WHERE n."TerminalId"=terminal
                  AND (n."DisplayName" IS DISTINCT FROM o."DisplayName" OR n."ParentId" IS DISTINCT FROM o."ParentId");
            END LOOP;
            RETURN NULL;
        END;
        $history$;

        CREATE FUNCTION maintenance.location_history_immutable() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $history$
        BEGIN
            RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Location history records are append only.';
        END;
        $history$;

        CREATE FUNCTION maintenance.location_history_head_identity() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, pg_temp AS $history$
        BEGIN
            IF NEW."TerminalId" IS DISTINCT FROM OLD."TerminalId"
               OR NEW."RecordingGenerationId" IS DISTINCT FROM OLD."RecordingGenerationId"
               OR NEW."LastTreeVersion" <> OLD."LastTreeVersion"+1 THEN
                RAISE EXCEPTION USING ERRCODE='23514', MESSAGE='Invalid location history head transition.';
            END IF;
            RETURN NEW;
        END;
        $history$;

        -- Names sort after the unchanged B2.3 acyclic AFTER STATEMENT triggers.
        CREATE TRIGGER locations_zz_history_insert AFTER INSERT ON maintenance."Locations"
            REFERENCING NEW TABLE AS history_new_rows FOR EACH STATEMENT
            EXECUTE FUNCTION maintenance.location_history_insert();
        CREATE TRIGGER locations_zz_history_update AFTER UPDATE ON maintenance."Locations"
            REFERENCING OLD TABLE AS history_old_rows NEW TABLE AS history_new_rows FOR EACH STATEMENT
            EXECUTE FUNCTION maintenance.location_history_update();
        CREATE TRIGGER history_revisions_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."LocationRevisions"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_history_immutable();
        CREATE TRIGGER history_changesets_immutable BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."LocationChangeSets"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_history_immutable();
        CREATE TRIGGER history_heads_no_removal BEFORE DELETE OR TRUNCATE ON maintenance."TerminalLocationHistoryHeads"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.location_history_immutable();
        CREATE TRIGGER history_heads_identity BEFORE UPDATE ON maintenance."TerminalLocationHistoryHeads"
            FOR EACH ROW EXECUTE FUNCTION maintenance.location_history_head_identity();

        REVOKE ALL ON FUNCTION maintenance.location_history_group(uuid), maintenance.location_history_insert(),
            maintenance.location_history_update(), maintenance.location_history_immutable(),
            maintenance.location_history_head_identity() FROM PUBLIC;
        ALTER FUNCTION maintenance.location_history_group(uuid) OWNER TO mega_location_history_writer;
        ALTER FUNCTION maintenance.location_history_insert() OWNER TO mega_location_history_writer;
        ALTER FUNCTION maintenance.location_history_update() OWNER TO mega_location_history_writer;
        REVOKE CREATE ON SCHEMA maintenance FROM mega_location_history_writer;

        -- Fail closed if database-specific default ACLs granted history access to another role.
        DO $history$
        DECLARE writer oid;
        BEGIN
            SELECT oid INTO STRICT writer FROM pg_catalog.pg_roles WHERE rolname='mega_location_history_writer';
            IF EXISTS(
                SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(c.relacl,pg_catalog.acldefault('r',c.relowner))) a
                WHERE n.nspname='maintenance'
                  AND c.relname IN ('TerminalLocationHistoryHeads','LocationChangeSets','LocationRevisions')
                  AND a.grantee NOT IN (c.relowner,writer)
            ) OR EXISTS(
                SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace
                CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(p.proacl,pg_catalog.acldefault('f',p.proowner))) a
                WHERE n.nspname='maintenance'
                  AND p.proname IN ('location_history_group','location_history_insert','location_history_update',
                                    'location_history_immutable','location_history_head_identity')
                  AND a.grantee <> p.proowner
            ) OR pg_catalog.has_schema_privilege('mega_location_history_writer','maintenance','CREATE')
              OR pg_catalog.has_table_privilege('mega_location_history_writer','maintenance."LocationRevisions"','UPDATE,DELETE,TRUNCATE,TRIGGER')
              OR pg_catalog.has_table_privilege('mega_location_history_writer','maintenance."LocationChangeSets"','UPDATE,DELETE,TRUNCATE,TRIGGER')
              OR pg_catalog.has_column_privilege('mega_location_history_writer','maintenance."TerminalLocationHistoryHeads"','RecordingGenerationId','UPDATE')
            THEN
                RAISE EXCEPTION USING ERRCODE='42501', MESSAGE='Unexpected location history privileges; operator review required.';
            END IF;
        END;
        $history$;
        """;
}
