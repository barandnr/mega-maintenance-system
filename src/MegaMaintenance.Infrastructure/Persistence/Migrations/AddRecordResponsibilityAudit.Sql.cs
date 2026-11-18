namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddRecordResponsibilityAudit
{
    private const string RecordAuditPreflight = """
        DO $preflight$
        BEGIN
            IF to_regclass('public."AspNetUsers"') IS NULL OR to_regclass('public."UserSessions"') IS NULL
                OR to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
                RAISE EXCEPTION 'Identity A2 must be migrated before B2.7.' USING ERRCODE='23514';
            END IF;
            IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261116074553_AddUserSessions') THEN
                RAISE EXCEPTION 'Identity A2 must be migrated before B2.7.' USING ERRCODE='23514';
            END IF;
            IF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_record_audit_writer'
                AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls)
                OR NOT pg_catalog.pg_has_role(current_user,'mega_record_audit_writer','SET') THEN
                RAISE EXCEPTION 'Prepare the restricted NOLOGIN record audit writer before this migration.' USING ERRCODE='42501';
            END IF;
            IF current_user='mega_record_audit_writer'
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members WHERE member='mega_record_audit_writer'::regrole)
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members WHERE roleid='mega_record_audit_writer'::regrole
                    AND (member<>current_user::regrole OR inherit_option OR NOT set_option OR admin_option))
                OR pg_catalog.has_schema_privilege('mega_record_audit_writer','maintenance','CREATE')
                OR EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname IN ('maintenance','public') AND c.relkind='r'
                        AND (c.relowner='mega_record_audit_writer'::regrole
                            OR has_table_privilege('mega_record_audit_writer',c.oid,'INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER')
                            OR has_any_column_privilege('mega_record_audit_writer',c.oid,'INSERT,UPDATE,REFERENCES')))
                OR has_column_privilege('mega_record_audit_writer','public."AspNetUsers"','PasswordHash','SELECT') THEN
                RAISE EXCEPTION 'The record audit writer has unexpected authority.' USING ERRCODE='42501';
            END IF;
        END;
        $preflight$;
        -- Stop all old/new writes while capturing the closed legacy set and installing mandatory capture.
        LOCK TABLE maintenance."Organizations",maintenance."Terminals",maintenance."Locations",
            maintenance."LocationRevisions",maintenance."FunctionalPositions",maintenance."FunctionalPositionRevisions",
            maintenance."PhysicalAssets",maintenance."AssetInstallations" IN ACCESS EXCLUSIVE MODE;
        """;

    private const string RecordAuditCrossContextIntegrity = """
        ALTER TABLE maintenance."RecordResponsibilities" ADD CONSTRAINT "FK_Responsibilities_Actor"
            FOREIGN KEY("CreatedByAccountId") REFERENCES public."AspNetUsers"("Id") ON DELETE RESTRICT;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_Actor"
            FOREIGN KEY("ActorAccountId") REFERENCES public."AspNetUsers"("Id") ON DELETE RESTRICT;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_Responsibility"
            FOREIGN KEY("RelatedResponsibilityId") REFERENCES maintenance."RecordResponsibilities"("Id")
            ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        """;

    private const string LegacyRows = """
        WITH source(kind,org,term,loc,pos,asset,installation,revision,source_at,work_term,work_org) AS (
            SELECT 1,"Id",NULL::uuid,NULL::uuid,NULL::uuid,NULL::uuid,NULL::uuid,NULL::bigint,"CreatedAtUtc",NULL::uuid,"Id" FROM maintenance."Organizations"
            UNION ALL SELECT 2,NULL,"Id",NULL,NULL,NULL,NULL,NULL,"CreatedAtUtc","Id",NULL FROM maintenance."Terminals"
            UNION ALL SELECT 3,NULL,"TerminalId","Id",NULL,NULL,NULL,NULL,"CreatedAtUtc","TerminalId",NULL FROM maintenance."Locations"
            UNION ALL SELECT 4,NULL,"TerminalId","LocationId",NULL,NULL,NULL,"RevisionNumber","RecordedAtUtc","TerminalId",NULL FROM maintenance."LocationRevisions"
            UNION ALL SELECT 5,NULL,"TerminalId",NULL,"Id",NULL,NULL,NULL,"CreatedAtUtc","TerminalId",NULL FROM maintenance."FunctionalPositions"
            UNION ALL SELECT 6,NULL,"TerminalId",NULL,"PositionId",NULL,NULL,"RevisionNumber","RecordedAtUtc","TerminalId",NULL FROM maintenance."FunctionalPositionRevisions"
            UNION ALL SELECT 7,NULL,NULL,NULL,NULL,"Id",NULL,NULL,"CreatedAtUtc",NULL,NULL FROM maintenance."PhysicalAssets"
            UNION ALL SELECT 8,NULL,NULL,NULL,NULL,NULL,"Id",NULL,"OpenedRecordedAtUtc","TerminalId",NULL FROM maintenance."AssetInstallations"
        ), legacy AS (
            SELECT *,md5('B27-responsibility|'||kind||'|'||coalesce(org::text,'')||'|'||coalesce(term::text,'')||'|'||coalesce(loc::text,'')||'|'||coalesce(pos::text,'')||'|'||coalesce(asset::text,'')||'|'||coalesce(installation::text,'')||'|'||coalesce(revision::text,''))::uuid rid,
                md5('B27-audit|'||kind||'|'||coalesce(org::text,'')||'|'||coalesce(term::text,'')||'|'||coalesce(loc::text,'')||'|'||coalesce(pos::text,'')||'|'||coalesce(asset::text,'')||'|'||coalesce(installation::text,'')||'|'||coalesce(revision::text,''))::uuid aid FROM source
        )
        """;

    private const string LegacyAuditInsert = """
        INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","TargetKind","TargetOrganizationId",
            "TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber",
            "ScopeTerminalId","ScopeOrganizationId","RelatedResponsibilityId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
        SELECT aid,3,1,kind,org,term,loc,pos,asset,installation,revision,work_term,work_org,rid,1,clock_timestamp(),1,
            md5('B27-legacy-observation|'||current_database())::uuid,pg_current_xact_id() FROM legacy;
        """;

    private const string LegacyResponsibilityInsert = """
        INSERT INTO maintenance."RecordResponsibilities"("Id","TargetKind","TargetOrganizationId","TargetTerminalId",
            "TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber",
            "WorkTerminalId","WorkOrganizationId","CreatedRecordedAtUtc","ObservedAtUtc","OriginKind","CreationAuditEventId")
        SELECT rid,kind,org,term,loc,pos,asset,installation,revision,work_term,work_org,source_at,clock_timestamp(),1,aid FROM legacy;
        """;

    private const string RecordActorProtocol = """
        CREATE FUNCTION maintenance.record_audit_assert_actor() RETURNS maintenance."AuditEvents"
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $actor$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE;
        BEGIN
            SELECT * INTO proof FROM maintenance."AuditEvents"
                WHERE "DatabaseTransactionId"=pg_current_xact_id() AND "EventKind"=1;
            IF NOT FOUND OR proof."ActorValidUntilUtc"<=clock_timestamp() THEN
                RAISE EXCEPTION 'Validated transaction actor required.' USING ERRCODE='28000';
            END IF;
            RETURN proof;
        END;
        $actor$;

        CREATE FUNCTION maintenance.record_audit_begin_actor(p_account uuid,p_session uuid) RETURNS uuid
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $begin$
        DECLARE account record; active_session record; observed timestamptz; correlation uuid;
        BEGIN
            IF p_account IS NULL OR p_session IS NULL OR p_account='00000000-0000-0000-0000-000000000000'::uuid
                OR p_session='00000000-0000-0000-0000-000000000000'::uuid THEN
                RAISE EXCEPTION 'Validated transaction actor required.' USING ERRCODE='28000';
            END IF;
            -- Same account-before-session order as A2. SHARE prevents revoke/deactivation until completion.
            SELECT "IsActive","TwoFactorEnabled","SecurityStamp" INTO account
                FROM public."AspNetUsers" WHERE "Id"=p_account FOR SHARE;
            IF NOT FOUND THEN RAISE EXCEPTION 'Validated transaction actor required.' USING ERRCODE='28000'; END IF;
            SELECT "RevokedAtUtc","IdleExpiresAtUtc","AbsoluteExpiresAtUtc","SecurityStampAtIssue" INTO active_session
                FROM public."UserSessions" WHERE "Id"=p_session AND "UserId"=p_account FOR SHARE;
            observed:=clock_timestamp();
            IF NOT FOUND OR NOT account."IsActive" OR account."TwoFactorEnabled"
                OR account."SecurityStamp" IS NULL OR account."SecurityStamp"=''
                OR active_session."SecurityStampAtIssue"<>account."SecurityStamp"
                OR active_session."RevokedAtUtc" IS NOT NULL OR active_session."IdleExpiresAtUtc"<=observed
                OR active_session."AbsoluteExpiresAtUtc"<=observed THEN
                RAISE EXCEPTION 'Validated transaction actor required.' USING ERRCODE='28000';
            END IF;
            correlation:=gen_random_uuid();
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                "ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId","ActorValidUntilUtc")
            VALUES(gen_random_uuid(),1,2,p_account,0,0,observed,2,correlation,pg_current_xact_id(),
                least(active_session."IdleExpiresAtUtc",active_session."AbsoluteExpiresAtUtc"));
            RETURN correlation;
        END;
        $begin$;

        CREATE FUNCTION maintenance.record_audit_append_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE;
        BEGIN
            IF TG_OP<>'INSERT' OR TG_LEVEL<>'ROW' OR current_user<>'mega_record_audit_writer' THEN
                RAISE EXCEPTION 'Record evidence is append-only and requires its protected writer.' USING ERRCODE='42501';
            END IF;
            IF TG_TABLE_NAME='AuditEvents' THEN
                NEW."RecordedAtUtc":=clock_timestamp();
                NEW."DatabaseTransactionId":=pg_current_xact_id();
                IF NEW."EventKind"<>1 THEN
                    proof:=maintenance.record_audit_assert_actor();
                    IF NEW."ActorKind"<>2 OR NEW."ActorAccountId" IS DISTINCT FROM proof."ActorAccountId"
                        OR NEW."CorrelationId"<>proof."CorrelationId" OR NEW."EventKind" NOT IN (2,3) THEN
                        RAISE EXCEPTION 'Invalid record audit context.' USING ERRCODE='23514';
                    END IF;
                END IF;
            ELSIF TG_TABLE_NAME='RecordResponsibilities' THEN
                proof:=maintenance.record_audit_assert_actor();
                IF NEW."OriginKind"<>2 OR NEW."CreatedByAccountId" IS DISTINCT FROM proof."ActorAccountId" THEN
                    RAISE EXCEPTION 'Invalid responsibility actor.' USING ERRCODE='23514';
                END IF;
                NEW."ObservedAtUtc":=clock_timestamp();
                NEW."CreatedRecordedAtUtc":=NEW."ObservedAtUtc";
            ELSE
                RAISE EXCEPTION 'Invalid evidence trigger context.' USING ERRCODE='42501';
            END IF;
            RETURN NEW;
        END;
        $guard$;
        CREATE TRIGGER audit_events_insert BEFORE INSERT ON maintenance."AuditEvents"
            FOR EACH ROW EXECUTE FUNCTION maintenance.record_audit_append_guard();
        CREATE TRIGGER responsibilities_insert BEFORE INSERT ON maintenance."RecordResponsibilities"
            FOR EACH ROW EXECUTE FUNCTION maintenance.record_audit_append_guard();
        CREATE TRIGGER audit_events_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."AuditEvents"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.record_audit_append_guard();
        CREATE TRIGGER responsibilities_append_only BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."RecordResponsibilities"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.record_audit_append_guard();
        """;

    private const string CaptureTarget = """
            CASE TG_TABLE_NAME
                WHEN 'Organizations' THEN kind:=1; org:=NEW."Id"; work_org:=org;
                WHEN 'Terminals' THEN kind:=2; term:=NEW."Id"; work_term:=term;
                WHEN 'Locations' THEN kind:=3; term:=NEW."TerminalId"; loc:=NEW."Id"; work_term:=term;
                WHEN 'LocationRevisions' THEN kind:=4; term:=NEW."TerminalId"; loc:=NEW."LocationId"; revision:=NEW."RevisionNumber"; work_term:=term;
                WHEN 'FunctionalPositions' THEN kind:=5; term:=NEW."TerminalId"; pos:=NEW."Id"; work_term:=term;
                WHEN 'FunctionalPositionRevisions' THEN kind:=6; term:=NEW."TerminalId"; pos:=NEW."PositionId"; revision:=NEW."RevisionNumber"; work_term:=term;
                WHEN 'PhysicalAssets' THEN kind:=7; asset:=NEW."Id";
                WHEN 'AssetInstallations' THEN kind:=8; installation:=NEW."Id"; work_term:=NEW."TerminalId";
                ELSE RAISE EXCEPTION 'Invalid record capture target.' USING ERRCODE='42501';
            END CASE;
        """;

    private static string RecordCaptureProtocol => """
        CREATE FUNCTION maintenance.record_audit_capture() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $capture$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE; kind integer; org uuid; term uuid; loc uuid; pos uuid;
            asset uuid; installation uuid; revision bigint; work_term uuid; work_org uuid; rid uuid; aid uuid;
        BEGIN
            IF TG_WHEN<>'AFTER' OR TG_LEVEL<>'ROW' OR TG_OP NOT IN ('INSERT','UPDATE') THEN
                RAISE EXCEPTION 'Invalid record capture context.' USING ERRCODE='42501';
            END IF;
            proof:=maintenance.record_audit_assert_actor();
        """ + CaptureTarget + """
            IF TG_OP='INSERT' THEN rid:=gen_random_uuid();
            ELSE
                SELECT "Id" INTO STRICT rid FROM maintenance."RecordResponsibilities"
                WHERE ROW("TargetKind","TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId",
                    "TargetAssetId","TargetInstallationId","TargetRevisionNumber")
                    IS NOT DISTINCT FROM ROW(kind,org,term,loc,pos,asset,installation,revision);
            END IF;
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                "TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId",
                "TargetInstallationId","TargetRevisionNumber","ScopeTerminalId","ScopeOrganizationId",
                "RelatedResponsibilityId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES(gen_random_uuid(),2,2,proof."ActorAccountId",kind,org,term,loc,pos,asset,installation,revision,
                work_term,work_org,rid,0,clock_timestamp(),2,proof."CorrelationId",pg_current_xact_id());
            IF TG_OP='INSERT' THEN
                aid:=gen_random_uuid();
                INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                    "TargetOrganizationId","TargetTerminalId","TargetLocationId","TargetPositionId","TargetAssetId",
                    "TargetInstallationId","TargetRevisionNumber","ScopeTerminalId","ScopeOrganizationId",
                    "RelatedResponsibilityId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
                VALUES(aid,3,2,proof."ActorAccountId",kind,org,term,loc,pos,asset,installation,revision,
                    work_term,work_org,rid,0,clock_timestamp(),2,proof."CorrelationId",pg_current_xact_id());
                INSERT INTO maintenance."RecordResponsibilities"("Id","TargetKind","TargetOrganizationId","TargetTerminalId",
                    "TargetLocationId","TargetPositionId","TargetAssetId","TargetInstallationId","TargetRevisionNumber",
                    "WorkTerminalId","WorkOrganizationId","CreatedByAccountId","CreatedRecordedAtUtc","ObservedAtUtc",
                    "OriginKind","CreationAuditEventId")
                VALUES(rid,kind,org,term,loc,pos,asset,installation,revision,work_term,work_org,proof."ActorAccountId",
                    clock_timestamp(),clock_timestamp(),2,aid);
            END IF;
            RETURN NEW;
        END;
        $capture$;

        CREATE FUNCTION maintenance.record_audit_require_complete() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $complete$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE; kind integer; org uuid; term uuid; loc uuid; pos uuid;
            asset uuid; installation uuid; revision bigint; work_term uuid; work_org uuid;
        BEGIN
            proof:=maintenance.record_audit_assert_actor();
        """ + CaptureTarget + """
            IF NOT EXISTS(SELECT 1 FROM maintenance."RecordResponsibilities" r JOIN maintenance."AuditEvents" a
                ON a."Id"=r."CreationAuditEventId"
                WHERE ROW(r."TargetKind",r."TargetOrganizationId",r."TargetTerminalId",r."TargetLocationId",r."TargetPositionId",
                    r."TargetAssetId",r."TargetInstallationId",r."TargetRevisionNumber")
                    IS NOT DISTINCT FROM ROW(kind,org,term,loc,pos,asset,installation,revision)
                  AND r."OriginKind"=2 AND r."CreatedByAccountId"=proof."ActorAccountId"
                  AND a."EventKind"=3 AND a."ActorAccountId"=proof."ActorAccountId"
                  AND a."DatabaseTransactionId"=pg_current_xact_id() AND a."RelatedResponsibilityId"=r."Id"
                  AND a."CorrelationId"=proof."CorrelationId"
                  AND ROW(a."TargetKind",a."TargetOrganizationId",a."TargetTerminalId",a."TargetLocationId",a."TargetPositionId",
                    a."TargetAssetId",a."TargetInstallationId",a."TargetRevisionNumber")
                    IS NOT DISTINCT FROM ROW(kind,org,term,loc,pos,asset,installation,revision)
                  AND EXISTS(SELECT 1 FROM maintenance."AuditEvents" mutation
                    WHERE mutation."EventKind"=2 AND mutation."RelatedResponsibilityId"=r."Id"
                        AND mutation."DatabaseTransactionId"=pg_current_xact_id()
                        AND mutation."ActorAccountId"=proof."ActorAccountId"
                        AND mutation."CorrelationId"=proof."CorrelationId")) THEN
                RAISE EXCEPTION 'Record responsibility and audit must commit atomically.' USING ERRCODE='23514';
            END IF;
            RETURN NULL;
        END;
        $complete$;
        """;

    private static string RecordCaptureTriggers
    {
        get
        {
            string[] tables = ["Organizations", "Terminals", "Locations", "LocationRevisions", "FunctionalPositions",
                "FunctionalPositionRevisions", "PhysicalAssets", "AssetInstallations"];
            return string.Join("\n", tables.Select(table => $$"""
                CREATE TRIGGER b27_record_capture AFTER INSERT OR UPDATE ON maintenance."{{table}}"
                    FOR EACH ROW EXECUTE FUNCTION maintenance.record_audit_capture();
                CREATE CONSTRAINT TRIGGER b27_record_complete AFTER INSERT ON maintenance."{{table}}"
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION maintenance.record_audit_require_complete();
                """));
        }
    }

    private const string RecordAuditPrivileges = """
        GRANT USAGE,CREATE ON SCHEMA maintenance TO mega_record_audit_writer;
        GRANT SELECT,INSERT ON maintenance."RecordResponsibilities",maintenance."AuditEvents" TO mega_record_audit_writer;
        GRANT SELECT("Id","IsActive","TwoFactorEnabled","SecurityStamp") ON public."AspNetUsers" TO mega_record_audit_writer;
        GRANT SELECT("Id","UserId","RevokedAtUtc","IdleExpiresAtUtc","AbsoluteExpiresAtUtc","SecurityStampAtIssue")
            ON public."UserSessions" TO mega_record_audit_writer;
        -- PostgreSQL row locks require UPDATE on at least one column. No identity/security state is writable.
        GRANT UPDATE("ConcurrencyStamp") ON public."AspNetUsers",public."UserSessions" TO mega_record_audit_writer;
        REVOKE ALL ON FUNCTION maintenance.record_audit_assert_actor(),maintenance.record_audit_begin_actor(uuid,uuid),
            maintenance.record_audit_append_guard(),maintenance.record_audit_capture(),maintenance.record_audit_require_complete() FROM PUBLIC;
        ALTER FUNCTION maintenance.record_audit_assert_actor() OWNER TO mega_record_audit_writer;
        ALTER FUNCTION maintenance.record_audit_begin_actor(uuid,uuid) OWNER TO mega_record_audit_writer;
        ALTER FUNCTION maintenance.record_audit_capture() OWNER TO mega_record_audit_writer;
        ALTER FUNCTION maintenance.record_audit_require_complete() OWNER TO mega_record_audit_writer;
        GRANT EXECUTE ON FUNCTION maintenance.record_audit_append_guard() TO mega_record_audit_writer;
        DO $grant$
        DECLARE migration_role text:=current_user;
        BEGIN
            SET LOCAL ROLE mega_record_audit_writer;
            EXECUTE format('GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid),maintenance.record_audit_assert_actor() TO %I',migration_role);
            EXECUTE format('SET LOCAL ROLE %I',migration_role);
        END;
        $grant$;
        REVOKE CREATE ON SCHEMA maintenance FROM mega_record_audit_writer;
        DO $acl$
        BEGIN
            IF EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                CROSS JOIN LATERAL aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) a
                WHERE n.nspname='maintenance' AND c.relname IN ('AuditEvents','RecordResponsibilities')
                    AND a.grantee NOT IN (c.relowner,'mega_record_audit_writer'::regrole))
                OR EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    CROSS JOIN LATERAL aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE n.nspname='maintenance' AND p.proname LIKE 'record_audit_%'
                        AND a.grantee NOT IN (current_user::regrole,'mega_record_audit_writer'::regrole))
                OR has_schema_privilege('mega_record_audit_writer','maintenance','CREATE') THEN
                RAISE EXCEPTION 'Unexpected record audit privileges; operator review required.' USING ERRCODE='42501';
            END IF;
        END;
        $acl$;
        """;
}
