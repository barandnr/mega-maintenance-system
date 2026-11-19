namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddAuthorityFoundation
{
    private const string AuthorityPreflight = """
        DO $preflight$
        BEGIN
            IF current_setting('server_version_num')::integer<180000
                OR NOT EXISTS(SELECT 1 FROM pg_extension e JOIN pg_namespace n ON n.oid=e.extnamespace WHERE e.extname='btree_gist' AND n.nspname='public') THEN
                RAISE EXCEPTION 'PostgreSQL 18 and operator-prepared public.btree_gist are required.' USING ERRCODE='23514';
            END IF;
            IF to_regclass('public."UserSessions"') IS NULL OR NOT EXISTS(
                SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261116074553_AddUserSessions') THEN
                RAISE EXCEPTION 'Identity A2 must be migrated before C1-A.' USING ERRCODE='23514';
            END IF;
            IF has_column_privilege('mega_record_audit_writer','public."AspNetUsers"','PasswordHash','SELECT')
                OR has_column_privilege('mega_record_audit_writer','public."AspNetUsers"','AccountKind','UPDATE')
                OR has_column_privilege('mega_record_audit_writer','public."AspNetUsers"','IsActive','UPDATE')
                OR has_column_privilege('mega_record_audit_writer','public."UserSessions"','RevokedAtUtc','UPDATE')
                OR EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                    CROSS JOIN LATERAL aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) a
                    WHERE n.nspname='maintenance' AND c.relname IN ('AuditEvents','RecordResponsibilities')
                        AND a.grantee NOT IN (c.relowner,'mega_record_audit_writer'::regrole))
                OR EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    WHERE n.nspname='maintenance' AND p.proname IN ('record_audit_begin_actor','record_audit_assert_actor','record_audit_capture','record_audit_require_complete')
                        AND (p.proowner<>'mega_record_audit_writer'::regrole OR NOT p.prosecdef)) THEN
                RAISE EXCEPTION 'Unexpected existing audit writer authority; operator review required.' USING ERRCODE='42501';
            END IF;
        END;
        $preflight$;
        LOCK TABLE maintenance."AuditEvents" IN ACCESS EXCLUSIVE MODE;
        """;

    private const string AuthorityIntegrity = """
        ALTER TABLE maintenance."OrganizationTerminalAssociations" ADD CONSTRAINT "EX_Association_Period"
            EXCLUDE USING gist ("OrganizationId" public.gist_uuid_ops WITH =,"TerminalId" public.gist_uuid_ops WITH =,
                tstzrange("ValidFromUtc","ValidUntilUtc",'[)') WITH &&);
        ALTER TABLE maintenance."AccountOrganizationMemberships" ADD CONSTRAINT "FK_Membership_Account"
            FOREIGN KEY("AccountId") REFERENCES public."AspNetUsers"("Id") ON DELETE RESTRICT;
        ALTER TABLE maintenance."AccountTerminalGrants" ADD CONSTRAINT "FK_TerminalGrant_Account"
            FOREIGN KEY("AccountId") REFERENCES public."AspNetUsers"("Id") ON DELETE RESTRICT;
        ALTER TABLE maintenance."OrganizationTerminalAssociations" ADD CONSTRAINT "FK_Association_CreationAudit"
            FOREIGN KEY("SourceEvidenceReference") REFERENCES maintenance."AuditEvents"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AccountTerminalGrants" ADD CONSTRAINT "FK_TerminalGrant_CreationAudit"
            FOREIGN KEY("SourceAuditEventId") REFERENCES maintenance."AuditEvents"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AccountPermissionGrants" ADD CONSTRAINT "FK_PermissionGrant_CreationAudit"
            FOREIGN KEY("GrantAuditEventId") REFERENCES maintenance."AuditEvents"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_Association"
            FOREIGN KEY("TargetAssociationId") REFERENCES maintenance."OrganizationTerminalAssociations"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_Membership"
            FOREIGN KEY("TargetMembershipAccountId") REFERENCES maintenance."AccountOrganizationMemberships"("AccountId") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_TerminalGrant"
            FOREIGN KEY("TargetTerminalGrantId") REFERENCES maintenance."AccountTerminalGrants"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_PermissionGrant"
            FOREIGN KEY("TargetPermissionGrantId") REFERENCES maintenance."AccountPermissionGrants"("Id") ON DELETE RESTRICT DEFERRABLE INITIALLY DEFERRED;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_AuthoritySource"
            FOREIGN KEY("AuthoritySourcePermissionGrantId") REFERENCES maintenance."AccountPermissionGrants"("Id") ON DELETE RESTRICT;
        ALTER TABLE maintenance."AuditEvents" ADD CONSTRAINT "FK_Audit_DelegationAuthority"
            FOREIGN KEY("DelegationAuthorityPermissionGrantId") REFERENCES maintenance."AccountPermissionGrants"("Id") ON DELETE RESTRICT;
        """;

    // Frozen migration policy v1. Module candidates and the broad inventory.write key are intentionally absent.
    private const string AuthorityPolicy = """
        CREATE FUNCTION maintenance.authority_policy(p_key text)
        RETURNS TABLE(code integer,kind integer,mode integer,roles integer[],resources integer[],delegable boolean,manage boolean)
        LANGUAGE sql IMMUTABLE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $policy$
            SELECT code,kind,mode,roles,resources,delegable,manage FROM (VALUES
                ('customer.inventory.read',1,2,1,ARRAY[1,2],ARRAY[1,2,3,4],true,false),
                ('customer.inventory.history.read',2,2,2,ARRAY[1,2],ARRAY[1,2,3,4,5],false,false),
                ('personnel.inventory.read',3,1,1,ARRAY[3,4,5,6],ARRAY[1,2,3,4],true,false),
                ('personnel.inventory.history.read',4,1,2,ARRAY[3,4,5,6],ARRAY[1,2,3,4,5],true,false),
                ('customer.employee.permissions.manage',5,2,1,ARRAY[1],ARRAY[1],false,true),
                ('personnel.authorization.manage',6,1,1,ARRAY[3,4],ARRAY[1],false,true),
                ('personnel.location.create',7,1,1,ARRAY[3,4,5,6],ARRAY[1],true,false),
                ('personnel.location.rename',8,1,1,ARRAY[3,4,5,6],ARRAY[2],true,false),
                ('personnel.location.reparent',9,1,1,ARRAY[3,4,5,6],ARRAY[2],true,false),
                ('personnel.position.create',10,1,1,ARRAY[3,4,5,6],ARRAY[3],true,false),
                ('personnel.position.revise',11,1,1,ARRAY[3,4,5,6],ARRAY[3],true,false),
                ('personnel.asset.create-and-install',12,1,1,ARRAY[3,4,5,6],ARRAY[2],true,false),
                ('personnel.installation.open',13,1,1,ARRAY[3,4,5,6],ARRAY[4],true,false),
                ('personnel.installation.close',14,1,1,ARRAY[3,4,5,6],ARRAY[5],true,false),
                ('personnel.installation.move',15,1,1,ARRAY[3,4,5,6],ARRAY[5],true,false),
                ('personnel.installation.replace',16,1,1,ARRAY[3,4,5,6],ARRAY[5],true,false)
            ) AS policy(key,code,kind,mode,roles,resources,delegable,manage) WHERE key=p_key;
        $policy$;

        CREATE FUNCTION maintenance.authority_same_scope(a maintenance."AccountTerminalGrants",b maintenance."AccountTerminalGrants")
        RETURNS boolean LANGUAGE sql IMMUTABLE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $scope$
            SELECT ROW(a."TerminalId",a."ScopeKind",a."OrganizationId",a."AssociationId")
                IS NOT DISTINCT FROM ROW(b."TerminalId",b."ScopeKind",b."OrganizationId",b."AssociationId");
        $scope$;

        CREATE FUNCTION maintenance.authority_expiry_subset(child timestamptz,parent timestamptz)
        RETURNS boolean LANGUAGE sql IMMUTABLE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $expiry$
            SELECT parent IS NULL OR (child IS NOT NULL AND child<=parent);
        $expiry$;
        """;

    private const string AuthorityLiveSource = """
        CREATE FUNCTION maintenance.authority_permission_live(p_id uuid) RETURNS boolean
        LANGUAGE sql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $live$
            WITH RECURSIVE chain(id,path,cycle,depth) AS (
                SELECT p_id,ARRAY[p_id],false,0
                UNION ALL
                SELECT edge.id,c.path||edge.id,edge.id=ANY(c.path),c.depth+1
                FROM chain c JOIN maintenance."AccountPermissionGrants" p ON p."Id"=c.id
                JOIN maintenance."AccountTerminalGrants" t ON t."Id"=p."TerminalGrantId"
                CROSS JOIN LATERAL (SELECT DISTINCT id FROM unnest(ARRAY[p."SourcePermissionGrantId",
                    p."DelegationAuthorityPermissionGrantId",t."AuthoritySourcePermissionGrantId"]) id WHERE id IS NOT NULL) edge
                WHERE NOT c.cycle AND c.depth<8
            ) SELECT EXISTS(SELECT 1 FROM chain) AND NOT EXISTS(
                SELECT 1 FROM chain c LEFT JOIN maintenance."AccountPermissionGrants" p ON p."Id"=c.id
                LEFT JOIN maintenance."AccountTerminalGrants" t ON t."Id"=p."TerminalGrantId"
                LEFT JOIN public."AspNetUsers" u ON u."Id"=t."AccountId"
                LEFT JOIN maintenance."AccountOrganizationMemberships" m ON m."AccountId"=t."AccountId"
                LEFT JOIN maintenance."OrganizationTerminalAssociations" a ON a."Id"=t."AssociationId"
                WHERE c.cycle OR c.depth>=8 OR p."Id" IS NULL OR t."Id" IS NULL OR u."Id" IS NULL
                    OR NOT u."IsActive" OR u."AccountKind"<>t."AccountKind"
                    OR p."RevokedAtUtc" IS NOT NULL OR t."RevokedAtUtc" IS NOT NULL
                    OR p."GrantedAtUtc">clock_timestamp() OR t."ValidFromUtc">clock_timestamp()
                    OR p."ValidUntilUtc"<=clock_timestamp() OR t."ValidUntilUtc"<=clock_timestamp()
                    OR (t."AccountKind"=2 AND (m."AccountId" IS NULL OR m."RevokedAtUtc" IS NOT NULL OR m."OrganizationId"<>t."OrganizationId"))
                    OR (t."ScopeKind"=2 AND (a."Id" IS NULL OR a."OrganizationId"<>t."OrganizationId" OR a."TerminalId"<>t."TerminalId"
                        OR (t."AccessMode"=1 AND p."OperationKey"<>'personnel.authorization.manage'
                            AND (a."ValidFromUtc">clock_timestamp() OR a."ValidUntilUtc"<=clock_timestamp())))));
        $live$;
        """;

    private const string AuthorityWriteGuard = """
        CREATE FUNCTION maintenance.authority_write_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE; account record; association maintenance."OrganizationTerminalAssociations"%ROWTYPE;
            parent maintenance."AccountTerminalGrants"%ROWTYPE; source maintenance."AccountPermissionGrants"%ROWTYPE;
            source_parent maintenance."AccountTerminalGrants"%ROWTYPE; manager maintenance."AccountPermissionGrants"%ROWTYPE;
            manager_parent maintenance."AccountTerminalGrants"%ROWTYPE; policy record; scope_terminal uuid; binding_changed boolean; observed timestamptz:=statement_timestamp();
        BEGIN
            IF TG_LEVEL<>'ROW' OR TG_OP NOT IN ('INSERT','UPDATE') OR current_user<>'mega_record_audit_writer' THEN
                RAISE EXCEPTION 'Authority requires its protected writer; deletion is forbidden.' USING ERRCODE='42501';
            END IF;
            IF current_setting('transaction_isolation')<>'read committed' THEN
                RAISE EXCEPTION 'Authority mutations require READ COMMITTED and fresh proof snapshots.' USING ERRCODE='25001';
            END IF;
            proof:=maintenance.record_audit_assert_actor();
            IF TG_OP='UPDATE' THEN
                IF TG_TABLE_NAME='OrganizationTerminalAssociations' THEN
                    IF ROW(NEW."Id",NEW."OrganizationId",NEW."TerminalId",NEW."ValidFromUtc",NEW."RecordedAtUtc",NEW."SourceEvidenceReference")
                        IS DISTINCT FROM ROW(OLD."Id",OLD."OrganizationId",OLD."TerminalId",OLD."ValidFromUtc",OLD."RecordedAtUtc",OLD."SourceEvidenceReference")
                        OR OLD."ValidUntilUtc" IS NOT NULL OR NEW."ValidUntilUtc" IS DISTINCT FROM observed OR observed<=OLD."ValidFromUtc" THEN
                        RAISE EXCEPTION 'Association binding is immutable; only a present-time close is allowed.' USING ERRCODE='23514';
                    END IF;
                ELSE
                    IF TG_TABLE_NAME='AccountOrganizationMemberships' THEN
                        binding_changed:=ROW(NEW."AccountId",NEW."OrganizationId",NEW."RecordedAtUtc")
                            IS DISTINCT FROM ROW(OLD."AccountId",OLD."OrganizationId",OLD."RecordedAtUtc");
                    ELSIF TG_TABLE_NAME='AccountTerminalGrants' THEN
                        binding_changed:=ROW(NEW."Id",NEW."AccountId",NEW."AccountKind",NEW."RoleCode",NEW."ScopeKind",NEW."TerminalId",NEW."OrganizationId",
                            NEW."AssociationId",NEW."AccessMode",NEW."ValidFromUtc",NEW."ValidUntilUtc",NEW."HistoryFromUtc",NEW."HistoryUntilUtc",NEW."SourceKind",NEW."AuthoritySourcePermissionGrantId",NEW."SourceAuditEventId")
                            IS DISTINCT FROM ROW(OLD."Id",OLD."AccountId",OLD."AccountKind",OLD."RoleCode",OLD."ScopeKind",OLD."TerminalId",OLD."OrganizationId",
                            OLD."AssociationId",OLD."AccessMode",OLD."ValidFromUtc",OLD."ValidUntilUtc",OLD."HistoryFromUtc",OLD."HistoryUntilUtc",OLD."SourceKind",OLD."AuthoritySourcePermissionGrantId",OLD."SourceAuditEventId");
                    ELSIF TG_TABLE_NAME='AccountPermissionGrants' THEN
                        -- Generated selector FK columns are not available in BEFORE triggers.
                        binding_changed:=ROW(NEW."Id",NEW."TerminalGrantId",NEW."OperationKey",NEW."ResourceSelectorKind",NEW."ResourceKind",NEW."ResourceId",
                            NEW."MayDelegate",NEW."AssignmentKind",NEW."SourcePermissionGrantId",NEW."DelegationAuthorityPermissionGrantId",NEW."GrantedAtUtc",NEW."ValidUntilUtc",NEW."GrantAuditEventId")
                            IS DISTINCT FROM ROW(OLD."Id",OLD."TerminalGrantId",OLD."OperationKey",OLD."ResourceSelectorKind",OLD."ResourceKind",OLD."ResourceId",
                            OLD."MayDelegate",OLD."AssignmentKind",OLD."SourcePermissionGrantId",OLD."DelegationAuthorityPermissionGrantId",OLD."GrantedAtUtc",OLD."ValidUntilUtc",OLD."GrantAuditEventId");
                    ELSE RAISE EXCEPTION 'Invalid authority binding context.' USING ERRCODE='42501';
                    END IF;
                    IF binding_changed
                        OR OLD."RevokedAtUtc" IS NOT NULL OR NEW."RevokedAtUtc" IS DISTINCT FROM observed THEN
                        RAISE EXCEPTION 'Authority binding is immutable; revoke and create a new record.' USING ERRCODE='23514';
                    END IF;
                END IF;
                RETURN NEW;
            END IF;
            IF TG_TABLE_NAME='OrganizationTerminalAssociations' THEN
                IF NEW."ValidFromUtc" IS DISTINCT FROM observed OR NEW."RecordedAtUtc" IS DISTINCT FROM observed OR NEW."ValidUntilUtc" IS NOT NULL THEN
                    RAISE EXCEPTION 'Backdating, future scheduling and historical relationship acceptance are closed.' USING ERRCODE='23514';
                END IF;
                NEW."SourceEvidenceReference":=gen_random_uuid();
                RETURN NEW;
            END IF;
            IF TG_TABLE_NAME='AccountOrganizationMemberships' THEN
                SELECT "AccountKind" INTO account FROM public."AspNetUsers" WHERE "Id"=NEW."AccountId" FOR UPDATE;
                IF NOT FOUND OR account."AccountKind"<>2 OR NEW."RevokedAtUtc" IS NOT NULL OR NEW."RecordedAtUtc" IS DISTINCT FROM observed THEN
                    RAISE EXCEPTION 'Only a present-time Customer membership may be recorded.' USING ERRCODE='23514';
                END IF;
                RETURN NEW;
            END IF;
            IF TG_TABLE_NAME='AccountTerminalGrants' THEN
                SELECT "AccountKind","IsActive" INTO account FROM public."AspNetUsers" WHERE "Id"=NEW."AccountId" FOR UPDATE;
                IF NOT FOUND OR account."AccountKind"<>NEW."AccountKind" OR NOT account."IsActive"
                    OR NEW."AccountId"='00000000-0000-0000-0000-000000000000'::uuid
                    OR NEW."TerminalId"='00000000-0000-0000-0000-000000000000'::uuid
                    OR NEW."ValidFromUtc" IS DISTINCT FROM observed OR NEW."RevokedAtUtc" IS NOT NULL THEN
                    RAISE EXCEPTION 'Invalid trusted account, terminal or grant time.' USING ERRCODE='23514';
                END IF;
                IF EXISTS(SELECT 1 FROM maintenance."AccountTerminalGrants" t WHERE t."AccountId"=NEW."AccountId"
                    AND t."RevokedAtUtc" IS NULL AND t."RoleCode"<>NEW."RoleCode") THEN
                    RAISE EXCEPTION 'One unrevoked business role per account is required.' USING ERRCODE='23514';
                END IF;
                IF NEW."ScopeKind"=2 THEN
                    SELECT * INTO association FROM maintenance."OrganizationTerminalAssociations" WHERE "Id"=NEW."AssociationId" FOR SHARE;
                    IF NOT FOUND OR association."OrganizationId" IS DISTINCT FROM NEW."OrganizationId" OR association."TerminalId"<>NEW."TerminalId" THEN
                        RAISE EXCEPTION 'Association binding mismatch.' USING ERRCODE='23514';
                    END IF;
                    IF NEW."AccessMode"=2 AND (NEW."HistoryFromUtc"<association."ValidFromUtc"
                        OR (association."ValidUntilUtc" IS NOT NULL AND NEW."HistoryUntilUtc">association."ValidUntilUtc")) THEN
                        RAISE EXCEPTION 'Historical window exceeds the recorded association period.' USING ERRCODE='23514';
                    END IF;
                END IF;
                IF NEW."AccountKind"=2 THEN
                    PERFORM 1 FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId"=NEW."AccountId"
                        AND "OrganizationId"=NEW."OrganizationId" AND "RevokedAtUtc" IS NULL FOR SHARE;
                    IF NOT FOUND OR NEW."ScopeKind"<>2 OR (NEW."AccessMode"=1
                        AND (association."ValidFromUtc">observed OR association."ValidUntilUtc"<=observed)) THEN
                        RAISE EXCEPTION 'Customer scope requires its own membership and live current association.' USING ERRCODE='23514';
                    END IF;
                END IF;
                IF NEW."SourceKind"=1 THEN
                    RAISE EXCEPTION 'Operator bootstrap is not implemented or enabled in C1-A.' USING ERRCODE='42501';
                END IF;
                SELECT * INTO source FROM maintenance."AccountPermissionGrants" WHERE "Id"=NEW."AuthoritySourcePermissionGrantId" FOR SHARE;
                IF NOT FOUND OR NOT maintenance.authority_permission_live(source."Id") OR source."OperationKey"<>'personnel.authorization.manage' THEN
                    RAISE EXCEPTION 'Live administrative source required.' USING ERRCODE='23514';
                END IF;
                SELECT * INTO STRICT source_parent FROM maintenance."AccountTerminalGrants" WHERE "Id"=source."TerminalGrantId" FOR SHARE;
                IF proof."ActorAccountId"<>source_parent."AccountId" OR NEW."AccountId"=source_parent."AccountId"
                    OR NOT maintenance.authority_same_scope(NEW,source_parent)
                    OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",source."ValidUntilUtc")
                    OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",source_parent."ValidUntilUtc")
                    OR NOT ((NEW."SourceKind"=2 AND source_parent."RoleCode"=3 AND NEW."RoleCode" IN (1,2,4,5,6))
                        OR (NEW."SourceKind"=3 AND source_parent."RoleCode"=4 AND NEW."RoleCode" IN (5,6))) THEN
                    RAISE EXCEPTION 'Administrative source cannot expand role, account, scope or validity.' USING ERRCODE='23514';
                END IF;
                NEW."SourceAuditEventId":=gen_random_uuid();
                RETURN NEW;
            END IF;
            SELECT * INTO parent FROM maintenance."AccountTerminalGrants" WHERE "Id"=NEW."TerminalGrantId" FOR SHARE;
            IF NOT FOUND THEN RAISE EXCEPTION 'Parent terminal grant required.' USING ERRCODE='23503'; END IF;
            SELECT "AccountKind","IsActive" INTO account FROM public."AspNetUsers" WHERE "Id"=parent."AccountId" FOR UPDATE;
            SELECT * INTO policy FROM maintenance.authority_policy(NEW."OperationKey");
            IF NOT FOUND OR policy.kind<>parent."AccountKind" OR NOT parent."RoleCode"=ANY(policy.roles)
                OR parent."AccessMode"<>policy.mode OR parent."RevokedAtUtc" IS NOT NULL OR NOT account."IsActive"
                OR account."AccountKind"<>parent."AccountKind" OR parent."ValidUntilUtc"<=observed
                OR NEW."GrantedAtUtc" IS DISTINCT FROM observed OR NEW."RevokedAtUtc" IS NOT NULL
                OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",parent."ValidUntilUtc")
                OR (policy.manage AND NEW."ResourceSelectorKind"<>1)
                OR (NEW."MayDelegate" AND (NOT policy.delegable OR parent."RoleCode" NOT IN (1,3,4))) THEN
                RAISE EXCEPTION 'Operation, role, mode, selector or delegation policy rejected.' USING ERRCODE='23514';
            END IF;
            IF parent."AuthoritySourcePermissionGrantId" IS NOT NULL AND NOT maintenance.authority_permission_live(parent."AuthoritySourcePermissionGrantId") THEN
                RAISE EXCEPTION 'Parent authority source is no longer live.' USING ERRCODE='23514';
            END IF;
            IF parent."AccountKind"=2 THEN
                PERFORM 1 FROM maintenance."AccountOrganizationMemberships" WHERE "AccountId"=parent."AccountId"
                    AND "OrganizationId"=parent."OrganizationId" AND "RevokedAtUtc" IS NULL FOR SHARE;
                IF NOT FOUND THEN RAISE EXCEPTION 'Live Customer membership required.' USING ERRCODE='23514'; END IF;
            END IF;
            IF parent."ScopeKind"=2 AND parent."AccessMode"=1 AND NEW."OperationKey"<>'personnel.authorization.manage' THEN
                PERFORM 1 FROM maintenance."OrganizationTerminalAssociations" WHERE "Id"=parent."AssociationId"
                    AND "ValidFromUtc"<=observed AND ("ValidUntilUtc" IS NULL OR "ValidUntilUtc">observed) FOR SHARE;
                IF NOT FOUND THEN RAISE EXCEPTION 'Live current association required for data permission.' USING ERRCODE='23514'; END IF;
            END IF;
            IF NEW."ResourceSelectorKind"=2 THEN
                IF NEW."ResourceKind" IS NULL OR NOT NEW."ResourceKind"=ANY(policy.resources) THEN
                    RAISE EXCEPTION 'Typed resource is not supported by this operation.' USING ERRCODE='23514';
                END IF;
                CASE NEW."ResourceKind"
                    WHEN 1 THEN SELECT "Id" INTO scope_terminal FROM maintenance."Terminals" WHERE "Id"=NEW."ResourceId";
                    WHEN 2 THEN SELECT "TerminalId" INTO scope_terminal FROM maintenance."Locations" WHERE "Id"=NEW."ResourceId";
                    WHEN 3 THEN SELECT "TerminalId" INTO scope_terminal FROM maintenance."FunctionalPositions" WHERE "Id"=NEW."ResourceId";
                    WHEN 4 THEN
                        PERFORM pg_advisory_xact_lock_shared(hashtextextended(NEW."ResourceId"::text,16026));
                        IF parent."AccessMode"=1 THEN
                            SELECT "TerminalId" INTO scope_terminal FROM maintenance."AssetInstallations"
                                WHERE "AssetId"=NEW."ResourceId" AND "ClosedRecordedAtUtc" IS NULL;
                        ELSE
                            SELECT "TerminalId" INTO scope_terminal FROM maintenance."AssetInstallations" WHERE "AssetId"=NEW."ResourceId"
                                AND "TerminalId"=parent."TerminalId" AND "OpenedRecordedAtUtc"<parent."HistoryUntilUtc"
                                AND ("ClosedRecordedAtUtc" IS NULL OR "ClosedRecordedAtUtc">parent."HistoryFromUtc") LIMIT 1;
                        END IF;
                    WHEN 5 THEN SELECT "TerminalId" INTO scope_terminal FROM maintenance."AssetInstallations" WHERE "Id"=NEW."ResourceId";
                    ELSE scope_terminal:=NULL;
                END CASE;
                IF scope_terminal IS DISTINCT FROM parent."TerminalId" THEN
                    RAISE EXCEPTION 'Resource must exist in the parent terminal.' USING ERRCODE='23514';
                END IF;
            END IF;
            IF NEW."AssignmentKind"=1 THEN
                RAISE EXCEPTION 'Operator bootstrap is not implemented or enabled in C1-A.' USING ERRCODE='42501';
            END IF;
            SELECT * INTO source FROM maintenance."AccountPermissionGrants" WHERE "Id"=NEW."SourcePermissionGrantId" FOR SHARE;
            IF NOT FOUND OR source."Id"=NEW."Id" OR NOT maintenance.authority_permission_live(source."Id") THEN
                RAISE EXCEPTION 'Live acyclic permission source required.' USING ERRCODE='23514';
            END IF;
            SELECT * INTO STRICT source_parent FROM maintenance."AccountTerminalGrants" WHERE "Id"=source."TerminalGrantId" FOR SHARE;
            IF source_parent."AccountId"=parent."AccountId" OR proof."ActorAccountId"<>source_parent."AccountId"
                OR NOT maintenance.authority_same_scope(parent,source_parent)
                OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",source."ValidUntilUtc")
                OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",source_parent."ValidUntilUtc") THEN
                RAISE EXCEPTION 'Permission source account, scope or expiry mismatch.' USING ERRCODE='23514';
            END IF;
            IF NEW."AssignmentKind"=2 THEN
                IF source_parent."RoleCode"<>3 OR source."OperationKey"<>'personnel.authorization.manage' OR parent."RoleCode"=3
                    OR NEW."DelegationAuthorityPermissionGrantId" IS NOT NULL THEN
                    RAISE EXCEPTION 'Administrative permission source rejected.' USING ERRCODE='23514';
                END IF;
            ELSE
                SELECT * INTO manager FROM maintenance."AccountPermissionGrants" WHERE "Id"=NEW."DelegationAuthorityPermissionGrantId" FOR SHARE;
                IF NOT FOUND OR NOT maintenance.authority_permission_live(manager."Id") THEN
                    RAISE EXCEPTION 'Separate live delegation authority required.' USING ERRCODE='23514';
                END IF;
                SELECT * INTO STRICT manager_parent FROM maintenance."AccountTerminalGrants" WHERE "Id"=manager."TerminalGrantId" FOR SHARE;
                IF NOT policy.delegable OR NOT source."MayDelegate" OR source."OperationKey"<>NEW."OperationKey"
                    OR source_parent."AccessMode"<>parent."AccessMode" OR manager_parent."AccountId"<>source_parent."AccountId"
                    OR NOT maintenance.authority_same_scope(parent,manager_parent)
                    OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",manager."ValidUntilUtc")
                    OR NOT maintenance.authority_expiry_subset(NEW."ValidUntilUtc",manager_parent."ValidUntilUtc")
                    OR (source."ResourceSelectorKind"=2 AND ROW(NEW."ResourceSelectorKind",NEW."ResourceKind",NEW."ResourceId")
                        IS DISTINCT FROM ROW(source."ResourceSelectorKind",source."ResourceKind",source."ResourceId"))
                    OR (parent."AccessMode"=2 AND (parent."HistoryFromUtc"<source_parent."HistoryFromUtc" OR parent."HistoryUntilUtc">source_parent."HistoryUntilUtc"))
                    OR NOT ((NEW."AssignmentKind"=3 AND source_parent."RoleCode"=1 AND parent."RoleCode"=2
                            AND NEW."OperationKey"='customer.inventory.read' AND manager."OperationKey"='customer.employee.permissions.manage')
                        OR (NEW."AssignmentKind"=4 AND source_parent."RoleCode"=4 AND parent."RoleCode" IN (5,6)
                            AND manager."OperationKey"='personnel.authorization.manage')) THEN
                    RAISE EXCEPTION 'Delegation cannot expand role, operation, selector, history or validity.' USING ERRCODE='23514';
                END IF;
            END IF;
            NEW."GrantAuditEventId":=gen_random_uuid();
            RETURN NEW;
        END;
        $guard$;
        """;

    private const string AuthorityCapture = """
        CREATE FUNCTION maintenance.authority_capture() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $capture$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE; parent maintenance."AccountTerminalGrants"%ROWTYPE;
            target_kind integer; event_kind integer; target_id uuid; audit_id uuid; scope_terminal uuid; scope_org uuid;
            operation_code integer; source_id uuid; manager_id uuid;
        BEGIN
            IF TG_LEVEL<>'ROW' OR TG_WHEN<>'AFTER' OR TG_OP NOT IN ('INSERT','UPDATE') THEN
                RAISE EXCEPTION 'Invalid authority capture context.' USING ERRCODE='42501';
            END IF;
            proof:=maintenance.record_audit_assert_actor();
            IF TG_TABLE_NAME='OrganizationTerminalAssociations' THEN
                target_kind:=1; event_kind:=15; target_id:=NEW."Id"; scope_terminal:=NEW."TerminalId"; scope_org:=NEW."OrganizationId";
                IF TG_OP='INSERT' THEN audit_id:=NEW."SourceEvidenceReference"; ELSE audit_id:=gen_random_uuid(); END IF;
            ELSIF TG_TABLE_NAME='AccountOrganizationMemberships' THEN
                target_kind:=4; event_kind:=15; target_id:=NEW."AccountId"; scope_org:=NEW."OrganizationId"; audit_id:=gen_random_uuid();
            ELSIF TG_TABLE_NAME='AccountTerminalGrants' THEN
                target_kind:=2; target_id:=NEW."Id"; scope_terminal:=NEW."TerminalId"; scope_org:=NEW."OrganizationId";
                source_id:=NEW."AuthoritySourcePermissionGrantId";
                IF TG_OP='INSERT' THEN event_kind:=12; audit_id:=NEW."SourceAuditEventId"; ELSE event_kind:=13; audit_id:=gen_random_uuid(); END IF;
            ELSIF TG_TABLE_NAME='AccountPermissionGrants' THEN
                target_kind:=3; target_id:=NEW."Id";
                SELECT * INTO STRICT parent FROM maintenance."AccountTerminalGrants" WHERE "Id"=NEW."TerminalGrantId";
                scope_terminal:=parent."TerminalId"; scope_org:=parent."OrganizationId";
                SELECT code INTO STRICT operation_code FROM maintenance.authority_policy(NEW."OperationKey");
                source_id:=NEW."SourcePermissionGrantId"; manager_id:=NEW."DelegationAuthorityPermissionGrantId";
                IF TG_OP='INSERT' THEN event_kind:=10; audit_id:=NEW."GrantAuditEventId"; ELSE event_kind:=11; audit_id:=gen_random_uuid(); END IF;
            ELSE RAISE EXCEPTION 'Invalid authority capture target.' USING ERRCODE='42501';
            END IF;
            INSERT INTO maintenance."AuditEvents"("Id","EventKind","ActorKind","ActorAccountId","TargetKind",
                "AuthorityTargetKind","TargetAssociationId","TargetMembershipAccountId","TargetTerminalGrantId","TargetPermissionGrantId",
                "AuthorityOperationCode","AuthoritySourcePermissionGrantId","DelegationAuthorityPermissionGrantId",
                "ScopeTerminalId","ScopeOrganizationId","ReasonCode","RecordedAtUtc","Outcome","CorrelationId","DatabaseTransactionId")
            VALUES(audit_id,event_kind,2,proof."ActorAccountId",0,target_kind,
                CASE WHEN target_kind=1 THEN target_id END,CASE WHEN target_kind=4 THEN target_id END,
                CASE WHEN target_kind=2 THEN target_id END,CASE WHEN target_kind=3 THEN target_id END,
                operation_code,source_id,manager_id,scope_terminal,scope_org,0,clock_timestamp(),2,proof."CorrelationId",pg_current_xact_id());
            IF TG_OP='UPDATE' THEN
                IF target_kind=1 THEN
                    UPDATE maintenance."AccountTerminalGrants" SET "RevokedAtUtc"=statement_timestamp()
                        WHERE "AssociationId"=NEW."Id" AND "AccountKind"=2 AND "AccessMode"=1 AND "RevokedAtUtc" IS NULL;
                    -- Retain the explicit personnel control plane, but close every current data permission.
                    UPDATE maintenance."AccountPermissionGrants" p SET "RevokedAtUtc"=statement_timestamp()
                        FROM maintenance."AccountTerminalGrants" t WHERE p."TerminalGrantId"=t."Id" AND t."AssociationId"=NEW."Id"
                            AND t."AccessMode"=1 AND p."OperationKey"<>'personnel.authorization.manage' AND p."RevokedAtUtc" IS NULL;
                ELSIF target_kind=4 THEN
                    UPDATE maintenance."AccountTerminalGrants" SET "RevokedAtUtc"=statement_timestamp()
                        WHERE "AccountId"=NEW."AccountId" AND "RevokedAtUtc" IS NULL;
                ELSIF target_kind=2 THEN
                    UPDATE maintenance."AccountPermissionGrants" SET "RevokedAtUtc"=statement_timestamp()
                        WHERE "TerminalGrantId"=NEW."Id" AND "RevokedAtUtc" IS NULL;
                ELSE
                    UPDATE maintenance."AccountPermissionGrants" SET "RevokedAtUtc"=statement_timestamp()
                        WHERE ("SourcePermissionGrantId"=NEW."Id" OR "DelegationAuthorityPermissionGrantId"=NEW."Id") AND "RevokedAtUtc" IS NULL;
                    UPDATE maintenance."AccountTerminalGrants" SET "RevokedAtUtc"=statement_timestamp()
                        WHERE "AuthoritySourcePermissionGrantId"=NEW."Id" AND "RevokedAtUtc" IS NULL;
                END IF;
            END IF;
            RETURN NEW;
        END;
        $capture$;

        CREATE FUNCTION maintenance.authority_require_complete() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $complete$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE; target_kind integer; target_id uuid; audit_id uuid; event_kind integer;
            scope_terminal uuid; scope_org uuid; operation_code integer; source_id uuid; manager_id uuid;
        BEGIN
            proof:=maintenance.record_audit_assert_actor();
            IF TG_TABLE_NAME='OrganizationTerminalAssociations' THEN
                target_kind:=1; target_id:=NEW."Id"; event_kind:=15; scope_terminal:=NEW."TerminalId"; scope_org:=NEW."OrganizationId";
                IF TG_OP='INSERT' THEN audit_id:=NEW."SourceEvidenceReference"; END IF;
            ELSIF TG_TABLE_NAME='AccountOrganizationMemberships' THEN
                target_kind:=4; target_id:=NEW."AccountId"; event_kind:=15; scope_org:=NEW."OrganizationId";
            ELSIF TG_TABLE_NAME='AccountTerminalGrants' THEN
                target_kind:=2; target_id:=NEW."Id"; scope_terminal:=NEW."TerminalId"; scope_org:=NEW."OrganizationId"; source_id:=NEW."AuthoritySourcePermissionGrantId";
                IF TG_OP='INSERT' THEN audit_id:=NEW."SourceAuditEventId"; event_kind:=12; ELSE event_kind:=13; END IF;
            ELSIF TG_TABLE_NAME='AccountPermissionGrants' THEN
                target_kind:=3; target_id:=NEW."Id"; source_id:=NEW."SourcePermissionGrantId"; manager_id:=NEW."DelegationAuthorityPermissionGrantId";
                SELECT "TerminalId","OrganizationId" INTO STRICT scope_terminal,scope_org FROM maintenance."AccountTerminalGrants" WHERE "Id"=NEW."TerminalGrantId";
                SELECT code INTO STRICT operation_code FROM maintenance.authority_policy(NEW."OperationKey");
                IF TG_OP='INSERT' THEN audit_id:=NEW."GrantAuditEventId"; event_kind:=10; ELSE event_kind:=11; END IF;
            ELSE RAISE EXCEPTION 'Invalid authority completeness target.' USING ERRCODE='42501';
            END IF;
            IF NOT EXISTS(SELECT 1 FROM maintenance."AuditEvents" a WHERE a."AuthorityTargetKind"=target_kind AND a."EventKind"=event_kind
                AND (audit_id IS NULL OR a."Id"=audit_id) AND a."DatabaseTransactionId"=pg_current_xact_id()
                AND a."ActorAccountId"=proof."ActorAccountId" AND a."CorrelationId"=proof."CorrelationId"
                AND a."ActorKind"=2 AND a."Outcome"=2 AND a."ReasonCode"=0
                AND CASE target_kind WHEN 1 THEN a."TargetAssociationId" WHEN 2 THEN a."TargetTerminalGrantId"
                    WHEN 3 THEN a."TargetPermissionGrantId" WHEN 4 THEN a."TargetMembershipAccountId" END=target_id
                AND ROW(a."ScopeTerminalId",a."ScopeOrganizationId",a."AuthorityOperationCode",a."AuthoritySourcePermissionGrantId",a."DelegationAuthorityPermissionGrantId")
                    IS NOT DISTINCT FROM ROW(scope_terminal,scope_org,operation_code,source_id,manager_id)) THEN
                RAISE EXCEPTION 'Authority mutation and its exact typed audit must commit atomically.' USING ERRCODE='23514';
            END IF;
            RETURN NULL;
        END;
        $complete$;

        CREATE FUNCTION maintenance.authority_account_kind_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $kind$
        BEGIN
            IF NEW."AccountKind" IS DISTINCT FROM OLD."AccountKind" THEN
                RAISE EXCEPTION 'Trusted account kind is immutable.' USING ERRCODE='23514';
            END IF;
            RETURN NEW;
        END;
        $kind$;
        CREATE TRIGGER c1_account_kind BEFORE UPDATE OF "AccountKind" ON public."AspNetUsers"
            FOR EACH ROW EXECUTE FUNCTION maintenance.authority_account_kind_guard();
        """;

    // Preserve B2.7's record/actor rules; accept C1 events only from nested protected capture triggers.
    private const string AuthorityAuditGuard = """
        CREATE OR REPLACE FUNCTION maintenance.record_audit_append_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
        DECLARE proof maintenance."AuditEvents"%ROWTYPE;
        BEGIN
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
                NEW."ObservedAtUtc":=clock_timestamp(); NEW."CreatedRecordedAtUtc":=NEW."ObservedAtUtc";
            ELSE RAISE EXCEPTION 'Invalid evidence trigger context.' USING ERRCODE='42501';
            END IF;
            RETURN NEW;
        END;
        $guard$;
        """;

    private static readonly string[] AuthorityTables =
    {
        "OrganizationTerminalAssociations", "AccountOrganizationMemberships", "AccountTerminalGrants", "AccountPermissionGrants"
    };

    private static string AuthorityTriggers => string.Join("\n", AuthorityTables.Select(table => $$"""
        CREATE TRIGGER c1_authority_write BEFORE INSERT OR UPDATE ON maintenance."{{table}}"
            FOR EACH ROW EXECUTE FUNCTION maintenance.authority_write_guard();
        CREATE TRIGGER c1_authority_no_delete BEFORE DELETE OR TRUNCATE ON maintenance."{{table}}"
            FOR EACH STATEMENT EXECUTE FUNCTION maintenance.authority_write_guard();
        CREATE TRIGGER c1_authority_capture AFTER INSERT OR UPDATE ON maintenance."{{table}}"
            FOR EACH ROW EXECUTE FUNCTION maintenance.authority_capture();
        CREATE CONSTRAINT TRIGGER c1_authority_complete AFTER INSERT OR UPDATE ON maintenance."{{table}}"
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION maintenance.authority_require_complete();
        """));

    private const string AuthorityPrivileges = """
        GRANT USAGE,CREATE ON SCHEMA maintenance TO mega_record_audit_writer;
        GRANT SELECT,INSERT ON maintenance."OrganizationTerminalAssociations",maintenance."AccountOrganizationMemberships",
            maintenance."AccountTerminalGrants",maintenance."AccountPermissionGrants" TO mega_record_audit_writer;
        GRANT UPDATE("ValidUntilUtc") ON maintenance."OrganizationTerminalAssociations" TO mega_record_audit_writer;
        GRANT UPDATE("RevokedAtUtc") ON maintenance."AccountOrganizationMemberships",maintenance."AccountTerminalGrants",maintenance."AccountPermissionGrants" TO mega_record_audit_writer;
        GRANT SELECT("AccountKind") ON public."AspNetUsers" TO mega_record_audit_writer;
        GRANT SELECT ON maintenance."Organizations",maintenance."Terminals",maintenance."Locations",maintenance."FunctionalPositions",
            maintenance."PhysicalAssets",maintenance."AssetInstallations" TO mega_record_audit_writer;
        DO $owners$
        DECLARE f record;
        BEGIN
            FOR f IN SELECT p.oid::regprocedure signature FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                WHERE n.nspname='maintenance' AND p.proname LIKE 'authority_%' LOOP
                EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC',f.signature);
                EXECUTE format('ALTER FUNCTION %s OWNER TO mega_record_audit_writer',f.signature);
            END LOOP;
        END;
        $owners$;
        REVOKE CREATE ON SCHEMA maintenance FROM mega_record_audit_writer;
        DO $acl$
        DECLARE principal record;
        BEGIN
            IF EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                CROSS JOIN LATERAL aclexplode(coalesce(c.relacl,acldefault('r',c.relowner))) a
                WHERE n.nspname='maintenance' AND c.relname IN ('OrganizationTerminalAssociations','AccountOrganizationMemberships','AccountTerminalGrants','AccountPermissionGrants')
                    AND a.grantee NOT IN (c.relowner,'mega_record_audit_writer'::regrole))
                OR EXISTS(SELECT 1 FROM pg_attribute c JOIN pg_class t ON t.oid=c.attrelid JOIN pg_namespace n ON n.oid=t.relnamespace
                    CROSS JOIN LATERAL aclexplode(c.attacl) a WHERE n.nspname='maintenance'
                    AND t.relname IN ('OrganizationTerminalAssociations','AccountOrganizationMemberships','AccountTerminalGrants','AccountPermissionGrants')
                    AND a.grantee NOT IN (t.relowner,'mega_record_audit_writer'::regrole))
                OR EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace
                    CROSS JOIN LATERAL aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE n.nspname='maintenance' AND p.proname LIKE 'authority_%' AND a.grantee<>p.proowner)
                OR has_schema_privilege('mega_record_audit_writer','maintenance','CREATE') THEN
                RAISE EXCEPTION 'Unexpected authority ACL; operator review required.' USING ERRCODE='42501';
            END IF;
            FOR principal IN SELECT r.oid FROM pg_roles r WHERE r.rolname IN ('mega_app_runtime','mega_record_audit_runtime','mega_history_runtime') LOOP
                IF EXISTS(SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace WHERE n.nspname='maintenance'
                    AND c.relname IN ('OrganizationTerminalAssociations','AccountOrganizationMemberships','AccountTerminalGrants','AccountPermissionGrants','AuditEvents','RecordResponsibilities')
                    AND (has_table_privilege(principal.oid,c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                        OR has_any_column_privilege(principal.oid,c.oid,'SELECT,INSERT,UPDATE,REFERENCES')))
                    OR EXISTS(SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='maintenance'
                        AND p.proname LIKE 'authority_%' AND has_function_privilege(principal.oid,p.oid,'EXECUTE')) THEN
                    RAISE EXCEPTION 'Runtime authority access must remain closed.' USING ERRCODE='42501';
                END IF;
            END LOOP;
        END;
        $acl$;
        """;
}
