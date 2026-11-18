namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddAssetInstallationHistory
{
    private static readonly string[] PositionRevisionColumns = ["TerminalId", "PositionId", "RevisionNumber"];
    private static readonly string[] TreeColumns = ["TerminalId", "TreeVersion"];
    private static readonly string[] LocationColumns = ["TerminalId", "Id"];
    private static readonly string[] AssetNumberColumns = ["AssetId", "InstallationNumber"];
    private static readonly string[] InstallationPositionColumns = ["TerminalId", "FunctionalPositionId", "PositionRevisionNumber"];
    private static readonly string[] InstallationLocationColumns = ["TerminalId", "LocationId"];
    private static readonly string[] InstallationTreeColumns = ["TerminalId", "OpenedTreeVersion"];
    private const string InstallationPreflight = """
        DO $preflight$
        BEGIN
            IF NOT EXISTS(SELECT 1 FROM pg_catalog.pg_roles WHERE rolname='mega_asset_installation_writer'
                AND NOT rolcanlogin AND NOT rolsuper AND NOT rolcreatedb AND NOT rolcreaterole
                AND NOT rolinherit AND NOT rolreplication AND NOT rolbypassrls)
                OR NOT pg_catalog.pg_has_role(current_user,'mega_asset_installation_writer','SET') THEN
                RAISE EXCEPTION 'Prepare the restricted NOLOGIN installation writer before this migration.' USING ERRCODE='42501';
            END IF;
            IF current_user='mega_asset_installation_writer'
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m JOIN pg_catalog.pg_roles r ON r.oid=m.member
                    WHERE r.rolname='mega_asset_installation_writer')
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_auth_members m
                    WHERE m.roleid='mega_asset_installation_writer'::regrole
                      AND (m.member<>current_user::regrole OR m.inherit_option OR NOT m.set_option OR m.admin_option))
                OR pg_catalog.has_schema_privilege('mega_asset_installation_writer','maintenance','CREATE')
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname='maintenance' AND (c.relowner='mega_asset_installation_writer'::regrole
                        OR pg_catalog.has_table_privilege('mega_asset_installation_writer',c.oid,'INSERT,UPDATE,DELETE,TRUNCATE,TRIGGER'))) THEN
                RAISE EXCEPTION 'The installation writer has unexpected authority.' USING ERRCODE='42501';
            END IF;
        END;
        $preflight$;
        """;

    private const string InstallationProtocol = """
        -- Markers are denial evidence only. Hash collisions and forged session locks can only deny.
        -- Shared two-int locks avoid inter-transaction contention and use objsubid=2.
        CREATE FUNCTION maintenance.asset_installation_position_mark(p_position uuid,p_installation boolean) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $marker$
        DECLARE own_namespace integer; opposite_namespace oid; position_key integer;
        BEGIN
            own_namespace := CASE WHEN p_installation THEN 1602602 ELSE 1602601 END;
            opposite_namespace := CASE WHEN p_installation THEN 1602601 ELSE 1602602 END;
            position_key := pg_catalog.hashtext(p_position::text);
            IF EXISTS(SELECT 1 FROM pg_catalog.pg_locks
                WHERE locktype='advisory' AND pid=pg_catalog.pg_backend_pid()
                  AND database=(SELECT oid FROM pg_catalog.pg_database WHERE datname=pg_catalog.current_database())
                  AND classid=opposite_namespace AND objid=(position_key::bigint & 4294967295)::oid
                  AND objsubid=2 AND granted AND mode IN ('ShareLock','ExclusiveLock')) THEN
                RAISE EXCEPTION 'Position revision and installation cannot share a transaction.' USING ERRCODE='25000';
            END IF;
            PERFORM pg_catalog.pg_advisory_xact_lock_shared(own_namespace,position_key);
        END;
        $marker$;

        CREATE FUNCTION maintenance.asset_installation_position_revision_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
        BEGIN
            IF TG_RELID <> 'maintenance."FunctionalPositionRevisions"'::regclass OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' THEN
                RAISE EXCEPTION 'Invalid position transaction guard context.' USING ERRCODE='42501';
            END IF;
            PERFORM maintenance.asset_installation_position_mark(NEW."PositionId",false);
            RETURN NEW;
        END;
        $guard$;
        CREATE TRIGGER functional_position_aa_installation_transaction BEFORE INSERT ON maintenance."FunctionalPositionRevisions"
            FOR EACH ROW EXECUTE FUNCTION maintenance.asset_installation_position_revision_guard();

        CREATE FUNCTION maintenance.asset_installation_statement_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $guard$
        BEGIN
            IF TG_RELID <> 'maintenance."AssetInstallations"'::regclass OR TG_LEVEL <> 'STATEMENT'
                OR TG_OP NOT IN ('INSERT','UPDATE') OR current_user <> 'mega_asset_installation_writer' THEN
                RAISE EXCEPTION 'Installation mutations require the controlled writer; history cannot be removed.' USING ERRCODE='42501';
            END IF;
            IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
                RAISE EXCEPTION 'Installation requires READ COMMITTED.' USING ERRCODE='25000';
            END IF;
            RETURN NULL;
        END;
        $guard$;

        -- The DDL-owned trigger is the narrow historical reader. Its mandatory INVOKER statement
        -- guard checks the effective writer before this DEFINER trigger can be reached.
        -- No callable general helper, history writer grant, history UPDATE or GUC authorization.
        CREATE FUNCTION maintenance.asset_installation_insert_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $insert$
        DECLARE last_installation maintenance."AssetInstallations"%ROWTYPE;
            selected_version bigint; selected_revision bigint; next_number bigint;
            ancestor uuid; parent uuid; visited uuid[] := ARRAY[]::uuid[]; recorded timestamptz;
        BEGIN
            IF TG_RELID <> 'maintenance."AssetInstallations"'::regclass OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW'
                OR pg_catalog.pg_trigger_depth() <> 1 THEN
                RAISE EXCEPTION 'Invalid installation insert trigger context.' USING ERRCODE='42501';
            END IF;
            IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
                RAISE EXCEPTION 'Installation requires READ COMMITTED.' USING ERRCODE='25000';
            END IF;
            PERFORM 1 FROM maintenance."PhysicalAssets" WHERE "Id"=NEW."AssetId";
            IF NOT FOUND THEN RAISE EXCEPTION 'Unknown physical asset.' USING ERRCODE='23503'; END IF;
            -- Bigint asset namespace is separate from two-int position markers. Collision only serializes.
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(NEW."AssetId"::text,16026));
            SELECT * INTO last_installation FROM maintenance."AssetInstallations"
                WHERE "AssetId"=NEW."AssetId" ORDER BY "InstallationNumber" DESC LIMIT 1;
            IF FOUND THEN
                IF last_installation."ClosedRecordedAtUtc" IS NULL THEN
                    RAISE EXCEPTION 'The asset already has an open installation.' USING ERRCODE='23505';
                END IF;
                IF last_installation."TerminalId" IS DISTINCT FROM NEW."TerminalId" THEN
                    RAISE EXCEPTION 'Cross-terminal installation transfer is not enabled.' USING ERRCODE='23514';
                END IF;
                IF last_installation."InstallationNumber"=9223372036854775807 THEN
                    RAISE EXCEPTION 'Installation sequence exhausted.' USING ERRCODE='23514';
                END IF;
                next_number := last_installation."InstallationNumber"+1;
            ELSE
                next_number := 1;
            END IF;
            IF NEW."InstallationNumber" IS NOT NULL AND NEW."InstallationNumber" IS DISTINCT FROM next_number THEN
                RAISE EXCEPTION 'Invalid installation number precondition.' USING ERRCODE='23514';
            END IF;
            PERFORM 1 FROM maintenance."Locations" WHERE "TerminalId"=NEW."TerminalId" AND "Id"=NEW."LocationId";
            IF NOT FOUND THEN RAISE EXCEPTION 'Unknown terminal/location pair.' USING ERRCODE='23503'; END IF;
            -- SHARE blocks the unchanged SERIALIZABLE history writer's FOR UPDATE/head increment.
            SELECT "LastTreeVersion" INTO selected_version FROM maintenance."TerminalLocationHistoryHeads"
                WHERE "TerminalId"=NEW."TerminalId" FOR SHARE;
            IF NOT FOUND OR selected_version < 1 OR NOT EXISTS(SELECT 1 FROM maintenance."LocationChangeSets"
                WHERE "TerminalId"=NEW."TerminalId" AND "TreeVersion"=selected_version) THEN
                RAISE EXCEPTION 'Missing committed location history cut.' USING ERRCODE='23514';
            END IF;
            IF NEW."OpenedTreeVersion" IS NOT NULL AND NEW."OpenedTreeVersion" IS DISTINCT FROM selected_version THEN
                RAISE EXCEPTION 'Stale location tree precondition.' USING ERRCODE='23514';
            END IF;
            ancestor := NEW."LocationId";
            LOOP
                IF ancestor=ANY(visited) THEN RAISE EXCEPTION 'Cyclic historical location ancestry.' USING ERRCODE='23514'; END IF;
                visited := pg_catalog.array_append(visited,ancestor);
                SELECT "ParentId" INTO parent FROM maintenance."LocationRevisions"
                    WHERE "TerminalId"=NEW."TerminalId" AND "LocationId"=ancestor AND "TreeVersion"<=selected_version
                    ORDER BY "TreeVersion" DESC,"RevisionNumber" DESC LIMIT 1;
                IF NOT FOUND THEN RAISE EXCEPTION 'Incomplete historical location ancestry.' USING ERRCODE='23514'; END IF;
                EXIT WHEN parent IS NULL;
                ancestor := parent;
            END LOOP;
            IF NEW."FunctionalPositionId" IS NULL THEN
                IF NEW."PositionRevisionNumber" IS NOT NULL THEN
                    RAISE EXCEPTION 'Position and revision must be provided together.' USING ERRCODE='23514';
                END IF;
                selected_revision := NULL;
            ELSE
                PERFORM maintenance.asset_installation_position_mark(NEW."FunctionalPositionId",true);
                PERFORM 1 FROM maintenance."FunctionalPositions"
                    WHERE "TerminalId"=NEW."TerminalId" AND "Id"=NEW."FunctionalPositionId" FOR SHARE;
                IF NOT FOUND THEN RAISE EXCEPTION 'Unknown terminal/position pair.' USING ERRCODE='23503'; END IF;
                -- A separate VOLATILE SPI query obtains the committed predecessor after any lock wait.
                SELECT max("RevisionNumber") INTO selected_revision FROM maintenance."FunctionalPositionRevisions"
                    WHERE "TerminalId"=NEW."TerminalId" AND "PositionId"=NEW."FunctionalPositionId";
                IF selected_revision IS NULL OR (NEW."PositionRevisionNumber" IS NOT NULL
                    AND NEW."PositionRevisionNumber" IS DISTINCT FROM selected_revision) THEN
                    RAISE EXCEPTION 'Missing revision or stale position revision precondition.' USING ERRCODE='23514';
                END IF;
            END IF;
            IF NEW."ClosedRecordedAtUtc" IS NOT NULL THEN
                RAISE EXCEPTION 'A new installation must be open.' USING ERRCODE='23514';
            END IF;
            recorded := pg_catalog.clock_timestamp();
            IF recorded < last_installation."ClosedRecordedAtUtc" THEN
                RAISE EXCEPTION 'Database clock precedes the previous closure.' USING ERRCODE='23514';
            END IF;
            NEW."InstallationNumber" := next_number;
            NEW."OpenedTreeVersion" := selected_version;
            NEW."PositionRevisionNumber" := selected_revision;
            NEW."OpenedRecordedAtUtc" := recorded;
            RETURN NEW;
        END;
        $insert$;

        CREATE FUNCTION maintenance.asset_installation_close_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $close$
        BEGIN
            IF TG_RELID <> 'maintenance."AssetInstallations"'::regclass OR TG_OP <> 'UPDATE' OR TG_LEVEL <> 'ROW'
                OR current_user <> 'mega_asset_installation_writer' THEN
                RAISE EXCEPTION 'Invalid installation close trigger context.' USING ERRCODE='42501';
            END IF;
            IF (pg_catalog.to_jsonb(NEW)-'ClosedRecordedAtUtc') IS DISTINCT FROM (pg_catalog.to_jsonb(OLD)-'ClosedRecordedAtUtc')
                OR OLD."ClosedRecordedAtUtc" IS NOT NULL OR NEW."ClosedRecordedAtUtc" IS NULL THEN
                RAISE EXCEPTION 'Only a single open-to-closed transition is permitted.' USING ERRCODE='23514';
            END IF;
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(OLD."AssetId"::text,16026));
            IF OLD."FunctionalPositionId" IS NOT NULL THEN
                PERFORM maintenance.asset_installation_position_mark(OLD."FunctionalPositionId",true);
            END IF;
            NEW."ClosedRecordedAtUtc" := pg_catalog.clock_timestamp();
            IF NEW."ClosedRecordedAtUtc" < OLD."OpenedRecordedAtUtc" THEN
                RAISE EXCEPTION 'Database clock precedes installation opening.' USING ERRCODE='23514';
            END IF;
            RETURN NEW;
        END;
        $close$;

        CREATE TRIGGER asset_installations_statement BEFORE INSERT OR UPDATE OR DELETE OR TRUNCATE
            ON maintenance."AssetInstallations" FOR EACH STATEMENT EXECUTE FUNCTION maintenance.asset_installation_statement_guard();
        CREATE TRIGGER asset_installations_insert BEFORE INSERT ON maintenance."AssetInstallations"
            FOR EACH ROW EXECUTE FUNCTION maintenance.asset_installation_insert_guard();
        CREATE TRIGGER asset_installations_close BEFORE UPDATE ON maintenance."AssetInstallations"
            FOR EACH ROW EXECUTE FUNCTION maintenance.asset_installation_close_guard();
        """;

    private const string InstallationCommands = """
        CREATE FUNCTION maintenance.asset_installation_open(p_asset uuid,p_terminal uuid,p_location uuid,
            p_position uuid DEFAULT NULL,p_expected_tree bigint DEFAULT NULL,p_expected_revision bigint DEFAULT NULL)
        RETURNS maintenance."AssetInstallations"
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $open$
        DECLARE result maintenance."AssetInstallations";
        BEGIN
            INSERT INTO maintenance."AssetInstallations"
                ("Id","AssetId","TerminalId","LocationId","FunctionalPositionId","PositionRevisionNumber","OpenedTreeVersion")
                VALUES(pg_catalog.gen_random_uuid(),p_asset,p_terminal,p_location,p_position,p_expected_revision,p_expected_tree)
                RETURNING * INTO result;
            RETURN result;
        END;
        $open$;

        CREATE FUNCTION maintenance.asset_installation_close(p_asset uuid,p_installation uuid)
        RETURNS maintenance."AssetInstallations"
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $close$
        DECLARE result maintenance."AssetInstallations";
        BEGIN
            IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
                RAISE EXCEPTION 'Installation requires READ COMMITTED.' USING ERRCODE='25000';
            END IF;
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(p_asset::text,16026));
            UPDATE maintenance."AssetInstallations" SET "ClosedRecordedAtUtc"=pg_catalog.clock_timestamp()
                WHERE "AssetId"=p_asset AND "Id"=p_installation AND "ClosedRecordedAtUtc" IS NULL RETURNING * INTO result;
            IF NOT FOUND THEN RAISE EXCEPTION 'Expected open installation does not exist.' USING ERRCODE='23514'; END IF;
            RETURN result;
        END;
        $close$;

        CREATE FUNCTION maintenance.asset_installation_move(p_asset uuid,p_installation uuid,p_location uuid,
            p_position uuid DEFAULT NULL,p_expected_tree bigint DEFAULT NULL,p_expected_revision bigint DEFAULT NULL)
        RETURNS maintenance."AssetInstallations"
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $move$
        DECLARE previous maintenance."AssetInstallations";
        BEGIN
            IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
                RAISE EXCEPTION 'Installation requires READ COMMITTED.' USING ERRCODE='25000';
            END IF;
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(p_asset::text,16026));
            SELECT * INTO previous FROM maintenance."AssetInstallations"
                WHERE "AssetId"=p_asset AND "Id"=p_installation AND "ClosedRecordedAtUtc" IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Expected open installation does not exist.' USING ERRCODE='23514'; END IF;
            IF previous."LocationId" IS NOT DISTINCT FROM p_location THEN
                RAISE EXCEPTION 'A move requires a different physical location.' USING ERRCODE='23514';
            END IF;
            PERFORM maintenance.asset_installation_close(p_asset,p_installation);
            RETURN maintenance.asset_installation_open(p_asset,previous."TerminalId",p_location,p_position,p_expected_tree,p_expected_revision);
        END;
        $move$;

        CREATE FUNCTION maintenance.asset_installation_replace(p_old_asset uuid,p_installation uuid,p_new_asset uuid)
        RETURNS maintenance."AssetInstallations"
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $replace$
        DECLARE previous maintenance."AssetInstallations";
        BEGIN
            IF p_old_asset IS NULL OR p_new_asset IS NULL OR p_old_asset=p_new_asset THEN
                RAISE EXCEPTION 'Replacement requires two distinct physical assets.' USING ERRCODE='23514';
            END IF;
            -- Order UUIDs before acquiring both transaction locks. Never order hash values.
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(LEAST(p_old_asset,p_new_asset)::text,16026));
            PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(GREATEST(p_old_asset,p_new_asset)::text,16026));
            previous := maintenance.asset_installation_close(p_old_asset,p_installation);
            RETURN maintenance.asset_installation_open(p_new_asset,previous."TerminalId",previous."LocationId",previous."FunctionalPositionId");
        END;
        $replace$;
        """;

    private const string InstallationPrivileges = """
        GRANT USAGE,CREATE ON SCHEMA maintenance TO mega_asset_installation_writer;
        GRANT SELECT,INSERT ON maintenance."AssetInstallations" TO mega_asset_installation_writer;
        GRANT UPDATE("ClosedRecordedAtUtc") ON maintenance."AssetInstallations" TO mega_asset_installation_writer;
        REVOKE ALL ON FUNCTION maintenance.asset_installation_position_mark(uuid,boolean),
            maintenance.asset_installation_position_revision_guard(),maintenance.asset_installation_statement_guard(),
            maintenance.asset_installation_insert_guard(),maintenance.asset_installation_close_guard(),
            maintenance.asset_installation_open(uuid,uuid,uuid,uuid,bigint,bigint),maintenance.asset_installation_close(uuid,uuid),
            maintenance.asset_installation_move(uuid,uuid,uuid,uuid,bigint,bigint),maintenance.asset_installation_replace(uuid,uuid,uuid) FROM PUBLIC;
        GRANT EXECUTE ON FUNCTION maintenance.asset_installation_position_mark(uuid,boolean) TO mega_asset_installation_writer;
        ALTER FUNCTION maintenance.asset_installation_open(uuid,uuid,uuid,uuid,bigint,bigint) OWNER TO mega_asset_installation_writer;
        ALTER FUNCTION maintenance.asset_installation_close(uuid,uuid) OWNER TO mega_asset_installation_writer;
        ALTER FUNCTION maintenance.asset_installation_move(uuid,uuid,uuid,uuid,bigint,bigint) OWNER TO mega_asset_installation_writer;
        ALTER FUNCTION maintenance.asset_installation_replace(uuid,uuid,uuid) OWNER TO mega_asset_installation_writer;
        -- Ownership transfer rewrites the old owner's ACL. Grant only after transfer, explicitly
        -- acting as the new NOINHERIT owner. The identifier comes solely from current_user.
        DO $grant_commands$
        DECLARE migrator name := current_user;
        BEGIN
            SET LOCAL ROLE mega_asset_installation_writer;
            EXECUTE pg_catalog.format('GRANT EXECUTE ON FUNCTION maintenance.asset_installation_open(uuid,uuid,uuid,uuid,bigint,bigint),
                maintenance.asset_installation_close(uuid,uuid),maintenance.asset_installation_move(uuid,uuid,uuid,uuid,bigint,bigint),
                maintenance.asset_installation_replace(uuid,uuid,uuid) TO %I',migrator);
            EXECUTE pg_catalog.format('SET LOCAL ROLE %I',migrator);
        END;
        $grant_commands$;
        REVOKE CREATE ON SCHEMA maintenance FROM mega_asset_installation_writer;
        DO $acl$
        DECLARE writer oid := 'mega_asset_installation_writer'::regrole; migrator oid := current_user::regrole;
        BEGIN
            IF EXISTS(SELECT 1 FROM pg_catalog.pg_class c
                CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(c.relacl,pg_catalog.acldefault('r',c.relowner))) a
                WHERE c.oid='maintenance."AssetInstallations"'::regclass AND a.grantee NOT IN(c.relowner,writer))
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_proc p JOIN pg_catalog.pg_namespace n ON n.oid=p.pronamespace
                    CROSS JOIN LATERAL pg_catalog.aclexplode(COALESCE(p.proacl,pg_catalog.acldefault('f',p.proowner))) a
                    WHERE n.nspname='maintenance' AND p.proname LIKE 'asset_installation_%'
                      AND a.grantee<>p.proowner AND NOT(a.grantee=writer AND p.proname='asset_installation_position_mark')
                      AND NOT(a.grantee=migrator AND p.proname IN('asset_installation_open','asset_installation_close',
                          'asset_installation_move','asset_installation_replace')))
                OR pg_catalog.has_schema_privilege('mega_asset_installation_writer','maintenance','CREATE')
                OR pg_catalog.has_table_privilege('mega_asset_installation_writer','maintenance."AssetInstallations"','UPDATE,DELETE,TRUNCATE,TRIGGER')
                OR EXISTS(SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid=c.relnamespace
                    WHERE n.nspname='maintenance' AND c.relname<>'AssetInstallations'
                      AND pg_catalog.has_any_column_privilege('mega_asset_installation_writer',c.oid,'INSERT,UPDATE,REFERENCES')) THEN
                RAISE EXCEPTION 'Unexpected installation privileges; operator review required.' USING ERRCODE='42501';
            END IF;
        END;
        $acl$;
        """;
}
