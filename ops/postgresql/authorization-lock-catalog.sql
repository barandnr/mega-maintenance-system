-- Shared migration/operator catalog assertions for the protected authorization locks.
-- Run with the effective DDL owner and SET LOCAL search_path = pg_catalog, pg_temp.
DO $authorization_lock_catalog$
DECLARE
    reader oid;
    runtime oid;
    migrator oid := current_user::regrole;
    guard oid := to_regprocedure('maintenance.c1_reject_authorization_lock_update()');
    installed boolean := guard IS NOT NULL;
    target record;
    rel oid;
    marker smallint;
    column_name text;
    expected_select boolean;
    expected_update boolean;
    target_relations oid[] := ARRAY[]::oid[];
    writer oid;
    writer_table_acl text[];
    writer_select_columns text[];
    writer_update_column text;
BEGIN
    IF current_setting('server_version_num')::integer / 10000 <> 18 THEN
        RAISE EXCEPTION 'Authorization locks require PostgreSQL 18.' USING ERRCODE = '42501';
    END IF;
    IF current_database() !~ '^[a-z0-9_]+_tests$'
        OR (NOT (coalesce(inet_client_addr() <<= inet '127.0.0.0/8' OR inet_client_addr() = inet '::1', false)
            AND coalesce(inet_server_addr() <<= inet '127.0.0.0/8' OR inet_server_addr() = inet '::1', false))
            AND NOT EXISTS (SELECT 1 FROM pg_database d WHERE d.datname = current_database()
                AND d.datname ~ '^mega_history_[a-f0-9]{32}_tests$'
                AND shobj_description(d.oid, 'pg_database') = 'mega-c1-c2a-isolated-pg18-fixture'))
        OR session_user <> current_user
        OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE oid = migrator AND rolcanlogin
            AND NOT (rolsuper OR rolcreaterole OR rolreplication OR rolbypassrls)) THEN
        RAISE EXCEPTION 'Authorization lock operations require an isolated test database and its direct restricted DDL login.'
            USING ERRCODE = '42501';
    END IF;
    IF to_regnamespace('public') IS NULL OR to_regnamespace('maintenance') IS NULL THEN
        RAISE EXCEPTION 'Required authorization lock schemas are missing.' USING ERRCODE = '42501';
    END IF;

    SELECT oid INTO reader FROM pg_roles WHERE rolname = 'mega_authorization_read_owner'
        AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls);
    SELECT oid INTO runtime FROM pg_roles WHERE rolname = 'mega_app_runtime'
        AND rolcanlogin AND NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls);
    IF reader IS NULL OR runtime IS NULL OR migrator IN (reader, runtime)
        OR pg_has_role(runtime, migrator, 'MEMBER')
        OR EXISTS (SELECT 1 FROM pg_auth_members WHERE member = reader OR roleid = reader)
        OR EXISTS (SELECT 1 FROM pg_shdepend WHERE refclassid = 'pg_authid'::regclass
            AND refobjid = reader AND deptype = 'o')
        OR has_database_privilege(reader, current_database(), 'CREATE')
        OR EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
            AND has_schema_privilege(reader, n.oid, 'CREATE'))
        OR has_parameter_privilege(reader, 'session_replication_role', 'SET')
        OR has_parameter_privilege(runtime, 'session_replication_role', 'SET')
        OR EXISTS (SELECT 1 FROM pg_default_acl d
            CROSS JOIN LATERAL aclexplode(d.defaclacl) a
            WHERE d.defaclrole = reader OR a.grantee = reader
                OR (d.defaclrole = migrator AND d.defaclobjtype IN ('r', 'f', 'n')
                    AND (d.defaclnamespace = 0 OR d.defaclnamespace IN ('public'::regnamespace, 'maintenance'::regnamespace))
                    AND a.grantee <> migrator)
                OR (a.grantee = 0 AND d.defaclobjtype IN ('r', 'n')
                    AND (d.defaclnamespace = 0 OR d.defaclnamespace IN ('public'::regnamespace, 'maintenance'::regnamespace)))) THEN
        RAISE EXCEPTION 'Unsafe authorization read role, owner graph or default ACL.' USING ERRCODE = '42501';
    END IF;

    IF NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = to_regclass('public."__EFMigrationsHistory"')
            AND relkind = 'r' AND relowner = migrator)
        OR NOT EXISTS (SELECT 1 FROM pg_class WHERE oid = to_regclass('maintenance."__EFMigrationsHistory"')
            AND relkind = 'r' AND relowner = migrator) THEN
        RAISE EXCEPTION 'Separate Identity and Maintenance histories under the approved DDL owner are required.'
            USING ERRCODE = '42501';
    END IF;
    IF EXISTS (SELECT 1 FROM pg_class c
        WHERE c.oid IN ('public."__EFMigrationsHistory"'::regclass, 'maintenance."__EFMigrationsHistory"'::regclass)
            AND (c.relpersistence <> 'p' OR c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity
                OR EXISTS (SELECT 1 FROM pg_inherits i WHERE i.inhrelid = c.oid OR i.inhparent = c.oid)
                OR EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid)
                OR EXISTS (SELECT 1 FROM pg_rewrite r WHERE r.ev_class = c.oid)
                OR EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = c.oid))) THEN
        RAISE EXCEPTION 'Unexpected migration history topology or trigger.' USING ERRCODE = '42501';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId" = '20261116074553_AddUserSessions')
        OR NOT EXISTS (SELECT 1 FROM maintenance."__EFMigrationsHistory" WHERE "MigrationId" = '20261119105238_AddAuthorityFoundation') THEN
        RAISE EXCEPTION 'Apply Identity A2 and Maintenance C1-A before authorization locks.' USING ERRCODE = '42501';
    END IF;

    IF has_schema_privilege(runtime, 'maintenance', 'CREATE')
        OR EXISTS (SELECT 1 FROM pg_roles r
            WHERE r.rolname IN ('mega_record_audit_writer', 'mega_location_history_writer', 'mega_asset_installation_writer')
                AND pg_has_role(runtime, r.oid, 'MEMBER'))
        OR EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspname !~ '^pg_'
            AND n.nspname NOT IN ('information_schema', 'public', 'maintenance')
            AND has_schema_privilege(reader, n.oid, 'USAGE'))
        OR EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND p.prosecdef
                AND has_function_privilege(reader, p.oid, 'EXECUTE')) THEN
        RAISE EXCEPTION 'Unsafe effective authority or callable authorization read surface.' USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1 FROM (VALUES
            ('mega_record_audit_writer', migrator, false, true),
            ('mega_location_history_writer', migrator, false, true),
            ('mega_asset_installation_writer', migrator, false, true),
            ('mega_record_audit_runtime', runtime, true, false)
        ) expected(role_name, member_oid, inherit_edge, set_edge)
        LEFT JOIN pg_roles r ON r.rolname = expected.role_name
        WHERE r.oid IS NULL
            OR r.rolcanlogin OR r.rolsuper OR r.rolcreatedb OR r.rolcreaterole OR r.rolinherit OR r.rolreplication OR r.rolbypassrls
            OR EXISTS (SELECT 1 FROM pg_auth_members WHERE member = r.oid)
            OR (SELECT count(*) FROM pg_auth_members WHERE roleid = r.oid) <> 1
            OR NOT EXISTS (SELECT 1 FROM pg_auth_members m WHERE m.roleid = r.oid AND m.member = expected.member_oid
                AND NOT m.admin_option AND m.inherit_option = expected.inherit_edge AND m.set_option = expected.set_edge)) THEN
        RAISE EXCEPTION 'Unexpected existing writer or record audit membership.' USING ERRCODE = '42501';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_proc p
            WHERE p.pronamespace = 'maintenance'::regnamespace
                AND p.proname = 'c1_reject_authorization_lock_update' AND p.oid IS DISTINCT FROM guard)
        OR (installed AND NOT EXISTS (
            SELECT 1 FROM pg_proc p JOIN pg_language l ON l.oid = p.prolang
            WHERE p.oid = guard AND p.proowner = migrator AND NOT p.prosecdef AND p.prorettype = 'trigger'::regtype
                AND l.lanname = 'plpgsql' AND p.provolatile = 'v'
                AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
                AND p.prosrc = $body$BEGIN RAISE EXCEPTION 'The authorization lock column cannot be updated.' USING ERRCODE = '23514'; END;$body$
                AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                    WHERE a.grantee <> migrator))) THEN
        RAISE EXCEPTION 'Unexpected authorization lock guard or EXECUTE ACL.' USING ERRCODE = '42501';
    END IF;

    FOR target IN
        SELECT m.*, shape.column_sha256, shape.constraint_sha256 FROM (VALUES
            ('public', 'AspNetUsers', 'Id',
                ARRAY['AccessFailedCount','AccountKind','ConcurrencyStamp','CreatedAtUtc','DeactivatedAtUtc','Email','EmailConfirmed','Id','IsActive',
                    'LockoutEnabled','LockoutEnd','NormalizedEmail','NormalizedUserName','PasswordHash','PhoneNumber',
                    'PhoneNumberConfirmed','SecurityStamp','TwoFactorEnabled','UserName'],
                ARRAY['Id'], ARRAY['c1_account_kind']),
            ('public', 'UserSessions', 'Id',
                ARRAY['AbsoluteExpiresAtUtc','ConcurrencyStamp','CreatedAtUtc','Id','IdleExpiresAtUtc','LastActivityAtUtc',
                    'RevocationReason','RevokedAtUtc','SecurityStampAtIssue','UserId'],
                ARRAY['Id','UserId'], ARRAY[]::text[]),
            ('maintenance', 'AccountOrganizationMemberships', 'AccountId',
                ARRAY['AccountId','OrganizationId','RecordedAtUtc','RevokedAtUtc'], ARRAY['AccountId','OrganizationId'],
                ARRAY['c1_authority_capture','c1_authority_complete','c1_authority_no_delete','c1_authority_write']),
            ('maintenance', 'OrganizationTerminalAssociations', 'Id',
                ARRAY['Id','OrganizationId','RecordedAtUtc','SourceEvidenceReference','TerminalId','ValidFromUtc','ValidUntilUtc'],
                ARRAY['Id','OrganizationId','TerminalId'],
                ARRAY['c1_authority_capture','c1_authority_complete','c1_authority_no_delete','c1_authority_write']),
            ('maintenance', 'AccountTerminalGrants', 'Id',
                ARRAY['AccessMode','AccountId','AccountKind','AssociationId','AuthoritySourcePermissionGrantId','HistoryFromUtc',
                    'HistoryUntilUtc','Id','OrganizationId','RevokedAtUtc','RoleCode','ScopeKind','SourceAuditEventId','SourceKind',
                    'TerminalId','ValidFromUtc','ValidUntilUtc'],
                ARRAY['Id','AccountId','TerminalId','OrganizationId','AssociationId'],
                ARRAY['c1_authority_capture','c1_authority_complete','c1_authority_no_delete','c1_authority_write']),
            ('maintenance', 'AccountPermissionGrants', 'Id',
                ARRAY['AssignmentKind','DelegationAuthorityPermissionGrantId','GrantAuditEventId','GrantedAtUtc','Id','MayDelegate',
                    'OperationKey','ResourceId','ResourceKind','ResourceSelectorKind','RevokedAtUtc','SelectorAssetId',
                    'SelectorInstallationId','SelectorLocationId','SelectorPositionId','SelectorTerminalId',
                    'SourcePermissionGrantId','TerminalGrantId','ValidUntilUtc'],
                ARRAY['Id','TerminalGrantId'],
                ARRAY['c1_authority_capture','c1_authority_complete','c1_authority_no_delete','c1_authority_write']),
            ('maintenance', 'TerminalLocationHistoryHeads', 'TerminalId',
                ARRAY['LastTreeVersion','RecordingGenerationId','TerminalId'], ARRAY['TerminalId'],
                ARRAY['history_heads_identity','history_heads_no_removal']),
            ('maintenance', 'FunctionalPositions', 'Id',
                ARRAY['CreatedAtUtc','Id','TerminalId'], ARRAY['Id','TerminalId'],
                ARRAY['b27_record_capture','b27_record_complete','functional_positions_immutable','functional_positions_require_initial_revision'])
        ) AS m(schema_name, table_name, key_name, columns, read_columns, triggers)
        JOIN (VALUES
            ('AccountOrganizationMemberships', 'a2da2ce19963b13ce251dd2c92b2ce5d1e284cdef811daff2463759a0e5f4898', 'b00fbdef36fb895e9b9dab19e9d76107e51299fc8587173633d50626527b4d52'),
            ('AccountPermissionGrants', 'a403ff1da69cfe37604bc64f373dd2b096c548e36ec9f80dc13227455e63376f', '7eb12bdc8482046d26ece1003d81c4783fe1c9d087bdcfdbe804e33c2211055d'),
            ('AccountTerminalGrants', 'fc19a472daee28e9ab1c79057e5dddeef0f08367c1eceb6860d16725d6ad3edd', '8a11bbeae19e908d4a91cd50e5369387155741667a94af94690aaa02e7422a8a'),
            ('AspNetUsers', '9363adbe5ba73bc139f9fb28329954b627d897683a6ba2a566e337420da2abaa', 'd0cdae76550c38445aeba166a0b16ecd4deb292a827f33afd295370aeb0cfc0c'),
            ('FunctionalPositions', 'd520fdc44ada7206ee1b4fbafcb1a9ad1ec3a61e8c8ad6ad244b0651a31eb357', '665577e74b837fa9b8cc34cce0d9b76806ca501f9ef9e6a1b04b498973a759e3'),
            ('OrganizationTerminalAssociations', '80b32c746b7001a76818542fee8cd79baf3ceea65ef1a8624a9f32be06b3c5d8', '0c63049f14091a842c06d0756032ad2d3a2ccfb91b273b3f83d0653fbbc7a83b'),
            ('TerminalLocationHistoryHeads', '727c523922e75b8ae41414e5cce85d50525703c4a14fe8804e12443e09595a8e', '7cbc2133cfbd023712a54d53a3de18c6b9344702c30c072ca8a56fa5d346f51f'),
            ('UserSessions', '75581284785be4c9f7d34d7e95060ee62c49d24e71e60cbbe6284893fdbf825c', 'b9a74d378082ffdead6f570dc25a093c4f7a0abe85e799be62f914647a4c2598')
        ) shape(table_name, column_sha256, constraint_sha256) USING (table_name)
    LOOP
        rel := to_regclass(format('%I.%I', target.schema_name, target.table_name));
        IF NOT EXISTS (SELECT 1 FROM pg_class c WHERE c.oid = rel AND c.relkind = 'r' AND c.relowner = migrator
                AND c.relpersistence = 'p' AND c.relreplident = 'd'
                AND NOT (c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity))
            OR EXISTS (SELECT 1 FROM pg_inherits WHERE inhrelid = rel OR inhparent = rel)
            OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = rel)
            OR EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = rel AND t.tgisinternal AND t.tgenabled <> 'O')
            OR EXISTS (SELECT 1 FROM pg_publication_tables p
                WHERE p.schemaname = target.schema_name AND p.tablename = target.table_name)
            OR EXISTS (SELECT 1 FROM pg_rewrite WHERE ev_class = rel)
            OR EXISTS (SELECT 1 FROM pg_depend d JOIN pg_rewrite r ON r.oid = d.objid
                WHERE d.classid = 'pg_rewrite'::regclass AND d.refclassid = 'pg_class'::regclass AND d.refobjid = rel)
            OR NOT EXISTS (SELECT 1 FROM pg_constraint pk JOIN pg_attribute a ON a.attrelid = pk.conrelid
                WHERE pk.conrelid = rel AND pk.contype = 'p' AND pk.convalidated AND a.attname = target.key_name
                    AND a.atttypid = 'uuid'::regtype AND a.attnotnull AND pk.conkey = ARRAY[a.attnum])
            OR EXISTS (SELECT 1 FROM unnest(target.read_columns) k(name) WHERE NOT EXISTS (
                SELECT 1 FROM pg_attribute a WHERE a.attrelid = rel AND a.attnum > 0 AND NOT a.attisdropped
                    AND a.attname = k.name AND a.atttypid = 'uuid'::regtype))
            OR ARRAY(SELECT a.attname::text FROM pg_attribute a WHERE a.attrelid = rel
                AND a.attnum > 0 AND NOT a.attisdropped AND a.attname <> 'c1_lock_only' ORDER BY a.attname::text COLLATE "C")
                <> ARRAY(SELECT c.name FROM unnest(target.columns) c(name) ORDER BY c.name COLLATE "C")
            OR ARRAY(SELECT t.tgname::text FROM pg_trigger t WHERE t.tgrelid = rel AND NOT t.tgisinternal
                AND t.tgname <> 'c1_authorization_lock_reject_update' ORDER BY t.tgname::text COLLATE "C")
                <> ARRAY(SELECT e.name FROM unnest(target.triggers) e(name) ORDER BY e.name COLLATE "C") THEN
            RAISE EXCEPTION 'Unexpected authorization lock table manifest: %.%.', target.schema_name, target.table_name
                USING ERRCODE = '42501';
        END IF;
        target_relations := array_append(target_relations, rel);

        SELECT attnum INTO marker FROM pg_attribute WHERE attrelid = rel
            AND attname = 'c1_lock_only' AND attnum > 0 AND NOT attisdropped;

        -- Canonical column/constraint metadata from the pinned PG18 predecessor. Ignore only the new marker.
        IF (SELECT encode(sha256(convert_to(string_agg(jsonb_build_array(a.attname::text,
                format_type(a.atttypid, a.atttypmod), a.attnotnull, a.attidentity::text, a.attgenerated::text,
                pg_get_expr(d.adbin, d.adrelid))::text, E'\n' ORDER BY a.attnum), 'UTF8')), 'hex')
            FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE a.attrelid = rel AND a.attnum > 0 AND NOT a.attisdropped AND a.attname <> 'c1_lock_only')
                IS DISTINCT FROM target.column_sha256
            OR (SELECT encode(sha256(convert_to(string_agg(jsonb_build_array(c.conname::text, c.contype::text,
                    c.convalidated, c.conenforced, c.condeferrable, c.condeferred, pg_get_constraintdef(c.oid))::text,
                    E'\n' ORDER BY c.conname::text COLLATE "C"), 'UTF8')), 'hex')
                FROM pg_constraint c WHERE c.conrelid = rel
                    AND (marker IS NULL OR c.contype <> 'n' OR c.conkey IS DISTINCT FROM ARRAY[marker]))
                IS DISTINCT FROM target.constraint_sha256 THEN
            RAISE EXCEPTION 'Unexpected column types, defaults or constraints on authorization lock target: %.%.',
                target.schema_name, target.table_name USING ERRCODE = '42501';
        END IF;

        IF EXISTS (
            SELECT 1 FROM pg_trigger t
            JOIN pg_proc p ON p.oid = t.tgfoid
            JOIN pg_namespace n ON n.oid = p.pronamespace
            JOIN (VALUES
                ('c1_account_kind', 'authority_account_kind_guard', 19, false, false, true),
                ('c1_authority_capture', 'authority_capture', 21, true, false, true),
                ('c1_authority_complete', 'authority_require_complete', 21, true, true, true),
                ('c1_authority_no_delete', 'authority_write_guard', 42, false, false, true),
                ('c1_authority_write', 'authority_write_guard', 23, false, false, true),
                ('b27_record_capture', 'record_audit_capture', 21, true, false, true),
                ('b27_record_complete', 'record_audit_require_complete', 5, true, true, true),
                ('functional_positions_immutable', 'functional_positions_reject_mutation', 58, false, false, false),
                ('functional_positions_require_initial_revision', 'functional_position_require_initial_revision', 5, false, true, false),
                ('history_heads_identity', 'location_history_head_identity', 19, false, false, false),
                ('history_heads_no_removal', 'location_history_immutable', 42, false, false, false)
            ) AS expected(trigger_name, function_name, trigger_type, definer, deferred, audit_owner)
                ON expected.trigger_name = t.tgname
            JOIN pg_language lang ON lang.oid = p.prolang
            -- Source fingerprints from the pinned ordinary and provider-idempotent legacy scripts.
            JOIN (VALUES
                ('authority_account_kind_guard', 'bc6223548e675d4bc3e3b6826bd815a5ff33d408161afa54acbedbb656a0290c', '9b19d2261e43351e0a9e2145c0224fd7e45ede3e94a048a3c82c787a15a5c881'),
                ('authority_capture', '4ffa7627041659570228d570e3496c805215148ad09c8e894c05e093cc764343', 'da246f7adaf81f0100bb81dfeb4282c148c53c5e701b523a4a39b07b071ab948'),
                ('authority_require_complete', 'fa2f0327527f353286952199e648cdb27a3ee031c17bfef0f95ece86d939fc0f', '224024e7802d62797df0d00d92a3a22418b043bee8f3cb0f27d05b1f8e656628'),
                ('authority_write_guard', '2493da34d4a3c1ce84bbfc57c338b8ab6d467fca907c80a5a08cd61cde6c0d27', 'ce8c7b8d029a7ec2284675aa187bfab248259e7cc1599bec319a6000615b4ea7'),
                ('functional_position_require_initial_revision', 'dba70fa6796d24418c3101484b2123b03bde501a6bb839178168af8869c91b1f', '03c77457884f667abdb75a90619cd03e58366923e1ec93a14859e8ab7b191efa'),
                ('functional_positions_reject_mutation', '079fdc1c67429a9e16eb99a3117f9777ac14ef7a38cf1575e2341facf0fee62b', '52cbb6f07333093e34fc235c872bbb9417de9377ffcaa1e05191be33b2f48f6e'),
                ('location_history_head_identity', '6edb6df3272bb4bb26eeafdf0d400f293120c88bac6852955d9e85d488fb1c9a', '0a97e437c0e01275c118c593d28302f48057ee50032cd81bcd95f06ec03557ca'),
                ('location_history_immutable', '08c3d5212292b13e6eafb88a4c21d9acd262744700e34c68810ecdd53899ba54', '37e94f536159a3cb83585efa5145caea609cb494ed3c0fe7e5cee28d59e6413a'),
                ('record_audit_capture', '61c583c6c4a613a539ebbe4dc9dcc915da2be8c8444d1fdda9b067ed594b74fd', '68ee6847786ce6cb7a54e29bf5224569951732aa9b6f0e0ab3d026db0c5259f8'),
                ('record_audit_require_complete', '063a1a748b1916d0d3fde1559a6005661fe1efda37783ee32decdbef0eb3d4d3', '2d9138d71b1288fbef4045383a4b822c97fa0b90ab795be7e6b8c50be91e985c')
            ) fingerprints(function_name, ordinary_sha256, idempotent_sha256) ON fingerprints.function_name = expected.function_name
            WHERE t.tgrelid = rel AND NOT t.tgisinternal
                AND (n.nspname <> 'maintenance' OR p.proname <> expected.function_name OR p.pronargs <> 0
                    OR p.proowner IS DISTINCT FROM CASE WHEN expected.audit_owner
                        THEN to_regrole('mega_record_audit_writer')::oid ELSE migrator END
                    OR p.prosecdef <> expected.definer OR p.prorettype <> 'trigger'::regtype
                    OR p.provolatile <> 'v' OR lang.lanname <> 'plpgsql'
                    OR encode(sha256(convert_to(replace(p.prosrc, E'\r\n', E'\n'), 'UTF8')), 'hex') NOT IN (fingerprints.ordinary_sha256, fingerprints.idempotent_sha256)
                    OR p.proconfig IS DISTINCT FROM ARRAY['search_path=pg_catalog, pg_temp']
                    OR t.tgtype <> expected.trigger_type OR t.tgenabled <> 'O' OR t.tgdeferrable <> expected.deferred
                    OR t.tginitdeferred <> expected.deferred OR t.tgnargs <> 0 OR t.tgqual IS NOT NULL
                    OR t.tgattr::text IS DISTINCT FROM CASE WHEN t.tgname = 'c1_account_kind'
                        THEN (SELECT a.attnum::text FROM pg_attribute a WHERE a.attrelid = rel AND a.attname = 'AccountKind')
                        ELSE '' END)) THEN
            RAISE EXCEPTION 'Unexpected existing guard on authorization lock target: %.%.', target.schema_name, target.table_name
                USING ERRCODE = '42501';
        END IF;

        writer := CASE WHEN target.table_name = 'TerminalLocationHistoryHeads'
            THEN to_regrole('mega_location_history_writer') ELSE to_regrole('mega_record_audit_writer') END;
        writer_table_acl := CASE WHEN target.schema_name = 'public' THEN ARRAY[]::text[]
            WHEN target.table_name = 'FunctionalPositions' THEN ARRAY['SELECT'] ELSE ARRAY['SELECT','INSERT'] END;
        writer_select_columns := CASE target.table_name
            WHEN 'AspNetUsers' THEN ARRAY['AccountKind','Id','IsActive','SecurityStamp','TwoFactorEnabled']
            WHEN 'UserSessions' THEN ARRAY['AbsoluteExpiresAtUtc','Id','IdleExpiresAtUtc','RevokedAtUtc','SecurityStampAtIssue','UserId']
            ELSE ARRAY[]::text[] END;
        writer_update_column := CASE WHEN target.schema_name = 'public' THEN 'ConcurrencyStamp'
            WHEN target.table_name = 'OrganizationTerminalAssociations' THEN 'ValidUntilUtc'
            WHEN target.table_name = 'TerminalLocationHistoryHeads' THEN 'LastTreeVersion'
            WHEN target.table_name = 'FunctionalPositions' THEN NULL ELSE 'RevokedAtUtc' END;

        IF writer IS NULL OR EXISTS (SELECT 1 FROM unnest(writer_table_acl) required(privilege)
                WHERE NOT has_table_privilege(writer, rel, required.privilege))
            OR EXISTS (SELECT 1 FROM unnest(writer_select_columns) required(column_name)
                WHERE NOT has_column_privilege(writer, rel, required.column_name, 'SELECT'))
            OR (writer_update_column IS NOT NULL AND NOT has_column_privilege(writer, rel, writer_update_column, 'UPDATE'))
            OR EXISTS (SELECT 1 FROM pg_class c
                CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) a
                WHERE c.oid = rel AND a.grantee <> migrator
                    AND (a.is_grantable OR NOT (
                        (a.grantee = writer AND a.privilege_type = ANY(writer_table_acl))
                        OR (target.schema_name = 'public' AND a.grantee = runtime
                            AND a.privilege_type IN ('SELECT', 'INSERT', 'UPDATE')))))
            OR EXISTS (SELECT 1 FROM pg_attribute c CROSS JOIN LATERAL aclexplode(c.attacl) a
                WHERE c.attrelid = rel AND a.grantee NOT IN (migrator, reader)
                    AND (a.is_grantable OR NOT (
                        (a.grantee = writer AND (
                            (a.privilege_type = 'SELECT' AND c.attname = ANY(writer_select_columns))
                            OR (a.privilege_type = 'UPDATE' AND c.attname IS NOT DISTINCT FROM writer_update_column)))
                        OR (target.schema_name = 'public' AND a.grantee = runtime
                            AND c.attname <> 'c1_lock_only' AND a.privilege_type IN ('SELECT', 'INSERT', 'UPDATE'))))) THEN
            RAISE EXCEPTION 'Unexpected existing writer or object ACL: %.%.', target.schema_name, target.table_name
                USING ERRCODE = '42501';
        END IF;

        IF has_table_privilege(reader, rel, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
            OR has_any_column_privilege(reader, rel, 'INSERT,REFERENCES')
            OR EXISTS (SELECT 1 FROM pg_class c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r',c.relowner))) a
                WHERE c.oid = rel AND a.grantee = 0)
            OR EXISTS (SELECT 1 FROM pg_attribute c CROSS JOIN LATERAL aclexplode(c.attacl) a
                WHERE c.attrelid = rel AND a.grantee = 0)
            OR (target.schema_name = 'maintenance' AND
                (has_table_privilege(runtime, rel, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                    OR has_any_column_privilege(runtime, rel, 'SELECT,INSERT,UPDATE,REFERENCES'))) THEN
            RAISE EXCEPTION 'Unsafe table ACL for authorization locks: %.%.', target.schema_name, target.table_name
                USING ERRCODE = '42501';
        END IF;

        IF installed IS DISTINCT FROM (marker IS NOT NULL)
            OR (NOT installed AND EXISTS (SELECT 1 FROM pg_trigger WHERE tgrelid = rel
                AND tgname = 'c1_authorization_lock_reject_update'))
            OR (installed AND (NOT EXISTS (
                SELECT 1 FROM pg_attribute a JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
                WHERE a.attrelid = rel AND a.attnum = marker AND a.atttypid = 'boolean'::regtype AND a.attnotnull
                    AND a.attidentity = '' AND a.attgenerated = '' AND pg_get_expr(d.adbin, d.adrelid) = 'false')
                OR NOT EXISTS (SELECT 1 FROM pg_constraint c WHERE c.conrelid = rel AND c.contype = 'n'
                    AND c.conkey = ARRAY[marker] AND c.convalidated AND c.conenforced AND NOT c.condeferrable)
                OR NOT EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = rel AND NOT t.tgisinternal
                    AND t.tgname = 'c1_authorization_lock_reject_update' AND t.tgfoid = guard
                    AND t.tgtype = 18 AND t.tgenabled = 'A' AND t.tgattr::text = marker::text
                    AND t.tgqual IS NULL AND t.tgnargs = 0 AND t.tgconstraint = 0))) THEN
            RAISE EXCEPTION 'Unexpected lock-only column or trigger: %.%.', target.schema_name, target.table_name
                USING ERRCODE = '42501';
        END IF;

        FOR column_name IN SELECT attname::text FROM pg_attribute WHERE attrelid = rel AND attnum > 0 AND NOT attisdropped LOOP
            expected_select := installed AND column_name = ANY(target.read_columns);
            expected_update := installed AND column_name = 'c1_lock_only';
            IF has_column_privilege(reader, rel, column_name, 'SELECT') IS DISTINCT FROM expected_select
                OR has_column_privilege(reader, rel, column_name, 'UPDATE') IS DISTINCT FROM expected_update
                OR has_column_privilege(reader, rel, column_name, 'SELECT WITH GRANT OPTION,UPDATE WITH GRANT OPTION') THEN
                RAISE EXCEPTION 'Unexpected effective column ACL: %.%.%.', target.schema_name, target.table_name, column_name
                    USING ERRCODE = '42501';
            END IF;
        END LOOP;
    END LOOP;

    IF EXISTS (
        SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND NOT c.oid = ANY(target_relations)
            AND CASE WHEN c.relkind = 'S' THEN has_sequence_privilege(reader, c.oid, 'USAGE,SELECT,UPDATE')
                WHEN c.relkind IN ('r', 'p', 'v', 'm', 'f') THEN
                    has_table_privilege(reader, c.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                        OR has_any_column_privilege(reader, c.oid, 'SELECT,INSERT,UPDATE,REFERENCES')
                ELSE false END) THEN
        RAISE EXCEPTION 'The authorization read role has unrelated effective data privileges.' USING ERRCODE = '42501';
    END IF;

    IF EXISTS (
        SELECT 1 FROM pg_shdepend d
        WHERE d.dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
            AND d.refclassid = 'pg_authid'::regclass AND d.refobjid = reader AND d.deptype = 'a'
            AND NOT (
                (d.classid = 'pg_namespace'::regclass AND d.objid IN ('public'::regnamespace, 'maintenance'::regnamespace))
                OR (d.classid = 'pg_class'::regclass AND d.objsubid > 0 AND d.objid = ANY(target_relations)))) THEN
        RAISE EXCEPTION 'The authorization read role has an unrelated object ACL.' USING ERRCODE = '42501';
    END IF;

    IF (installed AND NOT has_schema_privilege(reader, 'public', 'USAGE'))
        OR (CASE WHEN installed THEN 1 ELSE 0 END) <> (
            SELECT count(*) FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
            WHERE n.nspname = 'maintenance' AND a.grantee = reader
                AND a.privilege_type = 'USAGE' AND NOT a.is_grantable)
        OR EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
            WHERE a.grantee = reader AND (NOT installed OR n.nspname NOT IN ('public', 'maintenance')
                OR a.privilege_type <> 'USAGE' OR a.is_grantable)) THEN
        RAISE EXCEPTION 'Unexpected direct schema ACL for the authorization read role.' USING ERRCODE = '42501';
    END IF;
END;
$authorization_lock_catalog$;
