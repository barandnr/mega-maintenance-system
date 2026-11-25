-- Shared defensive catalog assertions for EF and the independent operator verifier.
DO $inventory_read_catalog$
DECLARE
    migrator oid := current_user::regrole;
    append_owner oid := to_regrole('mega_inventory_read_append_owner');
    facade_owner oid := to_regrole('mega_inventory_read_facade_owner');
    audit_writer oid := to_regrole('mega_record_audit_writer');
    audit_runtime oid := to_regrole('mega_record_audit_runtime');
    audit_rel oid := to_regclass('maintenance."AuditEvents"');
    responsibility_rel oid := to_regclass('maintenance."RecordResponsibilities"');
    receipt_rel oid := to_regclass('maintenance."InventoryReadAuditDetails"');
    nonce oid := to_regclass('maintenance.inventory_read_attempt_nonce');
    audit_guard oid := to_regprocedure('maintenance.record_audit_append_guard()');
    begin_actor oid := to_regprocedure('maintenance.record_audit_begin_actor(uuid,uuid)');
    assert_actor oid := to_regprocedure('maintenance.record_audit_assert_actor()');
    receipt_guard oid := to_regprocedure('maintenance.inventory_read_receipt_guard()');
    append_function oid := to_regprocedure('maintenance.append_inventory_read(uuid)');
    complete_function oid := to_regprocedure('maintenance.inventory_read_require_complete()');
    maintenance_schema oid := 'maintenance'::regnamespace;
    database_oid oid := (SELECT oid FROM pg_database WHERE datname = current_database());
    installed boolean := receipt_rel IS NOT NULL;
    audit_insert_columns CONSTANT text[] := ARRAY['Id','EventKind','ActorKind','ActorAccountId','TargetKind',
        'TargetAssetId','TargetInstallationId','ScopeTerminalId','ScopeOrganizationId','Outcome','ReasonCode',
        'CorrelationId','DatabaseTransactionId','RecordedAtUtc'];
    audit_select_columns CONSTANT text[] := array_append(audit_insert_columns, 'AuthorityTargetKind');
    target record;
    principal oid;
BEGIN
    IF current_user <> session_user OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE oid = migrator AND rolcanlogin
            AND NOT (rolsuper OR rolcreaterole OR rolreplication OR rolbypassrls))
        OR NOT EXISTS (SELECT 1 FROM pg_namespace WHERE oid = maintenance_schema AND nspowner = migrator)
        OR (SELECT count(*) FROM pg_roles WHERE oid IN (append_owner, facade_owner)
            AND NOT (rolcanlogin OR rolsuper OR rolcreatedb OR rolcreaterole OR rolinherit OR rolreplication OR rolbypassrls)) <> 2
        OR EXISTS (SELECT 1 FROM pg_db_role_setting WHERE setrole IN (append_owner, facade_owner))
        OR EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = migrator)
        OR EXISTS (SELECT 1 FROM pg_auth_members WHERE member = migrator AND roleid NOT IN (append_owner, audit_writer,
            'mega_location_history_writer'::regrole, 'mega_asset_installation_writer'::regrole))
        OR EXISTS (SELECT 1 FROM pg_auth_members m LEFT JOIN pg_roles g ON g.oid = m.grantor
            WHERE (m.roleid IN (append_owner, facade_owner) OR m.member IN (append_owner, facade_owner)
                OR m.grantor IN (append_owner, facade_owner))
                AND NOT (m.roleid = append_owner AND m.member = migrator AND g.rolsuper AND g.rolcanlogin
                    AND m.set_option AND NOT (m.inherit_option OR m.admin_option)))
        OR (SELECT count(*) FROM pg_auth_members WHERE roleid = append_owner) > 1 THEN
        RAISE EXCEPTION 'Unexpected inventory read owner attributes, DDL ownership or role graph.' USING ERRCODE = '42501';
    END IF;

    IF EXISTS (SELECT 1 FROM pg_roles r
        WHERE (r.oid IN (migrator, append_owner, facade_owner, audit_writer, audit_runtime)
            OR r.rolname IN ('mega_app_runtime', 'mega_history_runtime', 'mega_authorization_read_owner',
                'mega_location_history_writer', 'mega_asset_installation_writer'))
            AND has_parameter_privilege(r.oid, 'session_replication_role', 'SET,ALTER SYSTEM'))
        OR EXISTS (SELECT 1 FROM pg_default_acl d WHERE d.defaclrole IN (append_owner, facade_owner))
        OR EXISTS (SELECT 1 FROM pg_default_acl d CROSS JOIN LATERAL aclexplode(d.defaclacl) a
            WHERE a.grantee IN (append_owner, facade_owner)
                OR (d.defaclrole = migrator AND d.defaclobjtype IN ('r','f','S','n')
                    AND d.defaclnamespace IN (0, maintenance_schema) AND a.grantee <> migrator)) THEN
        RAISE EXCEPTION 'Unexpected inventory read default ACL or replication-mode privilege.' USING ERRCODE = '42501';
    END IF;

    IF installed IS DISTINCT FROM (nonce IS NOT NULL)
        OR installed IS DISTINCT FROM (receipt_guard IS NOT NULL)
        OR installed IS DISTINCT FROM (append_function IS NOT NULL)
        OR installed IS DISTINCT FROM (complete_function IS NOT NULL)
        OR EXISTS (SELECT 1 FROM pg_proc p WHERE p.pronamespace = maintenance_schema
            AND p.proname IN ('record_audit_append_guard', 'record_audit_begin_actor', 'record_audit_assert_actor',
                'inventory_read_receipt_guard', 'append_inventory_read', 'inventory_read_require_complete')
            AND NOT p.oid = ANY(array_remove(ARRAY[audit_guard, begin_actor, assert_actor,
                receipt_guard, append_function, complete_function], NULL))) THEN
        RAISE EXCEPTION 'Inventory read audit objects are incomplete or have an unexpected overload.' USING ERRCODE = '42501';
    END IF;

    -- Exact source fingerprints cover ordinary and provider-idempotent migration scripts.
    FOR target IN SELECT * FROM (VALUES
        (audit_guard, migrator, false, 'trigger'::regtype::oid, ARRAY[migrator, audit_writer],
            CASE WHEN installed THEN 'e5b24ad2e2b7b9e6535af15cf6c790dcd2536f8150498864aae1547b8d0fbea8'
                ELSE 'a9ef9eaa1454ecc430dfef8bf7d8da8f4a77c1765380035549ada57d60b21669' END,
            CASE WHEN installed THEN '8123dbe591bd86e33858fff19d35dd4d36fd592e7fad91c9896baa49882108e4'
                ELSE 'e5fa4f2ec8dc2b6a07cf31693d3eb7c5318490babb64392bda00baab4f499a0a' END, true),
        (begin_actor, audit_writer, true, 'uuid'::regtype::oid,
            ARRAY[audit_writer, migrator, audit_runtime] || CASE WHEN installed THEN ARRAY[facade_owner] ELSE ARRAY[]::oid[] END,
            '099df32879ecdc1fe2e86121beecf7cf90507780fc9959f810bdbe3e7a512442',
            '5a9e865a1e8eda978d01b6cfc3e48bb4931690a540e74043af6cc3648738ae2e', true),
        (assert_actor, audit_writer, true, (SELECT reltype FROM pg_class WHERE oid = audit_rel),
            ARRAY[audit_writer, migrator, audit_runtime] || CASE WHEN installed THEN ARRAY[append_owner, facade_owner] ELSE ARRAY[]::oid[] END,
            '16b28168db2115df78e3cd2dd89dfd4490c4a9a7196aafa2c2fd18a0e0e89c6a',
            '5cb0f225debbc3a21b021b9601bf0f5fdfcbc61059c4913afe34718dc3494920', true),
        (receipt_guard, migrator, false, 'trigger'::regtype::oid, ARRAY[migrator],
            '0fb05ad4f357ef6724248fe06a6988ecb1ea70f1a592d882d3333d0ae6541e83',
            '88a8a6a5a88ea44ab0a8d52cfa93770e1aa56f119c7b19243115fb204d39138d', installed),
        (append_function, append_owner, true, 'void'::regtype::oid, ARRAY[append_owner, facade_owner],
            'd26834bd95efbea00a4774ee3b973c92aad66f4359aa4cccfbea3904abc8ee97',
            '6cb01e017ba59514933564b3bd1e85794da3cbfc0164556ebc4374c257e9cb7a', installed),
        (complete_function, append_owner, true, 'trigger'::regtype::oid, ARRAY[append_owner],
            'cba24a3d50433d153b704670541095a5711e2f6f5a0b95ee8e86d36ac2d10da3',
            '6b9ee167d367947faaf919111286a95dc68dcca27c6f201c8583743151e8d820', installed)
    ) AS f(oid, owner_oid, definer, return_type, grantees, ordinary_hash, idempotent_hash, applies) WHERE f.applies LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_language l ON l.oid = p.prolang
            WHERE p.oid = target.oid AND p.proowner = target.owner_oid AND p.prosecdef = target.definer
                AND p.prorettype = target.return_type AND l.lanname = 'plpgsql' AND p.provolatile = 'v'
                AND p.prokind = 'f' AND p.proparallel = 'u' AND NOT (p.proretset OR p.proisstrict OR p.proleakproof)
                AND p.provariadic = 0 AND p.proallargtypes IS NULL AND p.pronargdefaults = 0
                AND p.proconfig = ARRAY['search_path=pg_catalog, pg_temp']
                AND encode(sha256(convert_to(replace(p.prosrc, E'\r\n', E'\n'), 'UTF8')), 'hex')
                    IN (target.ordinary_hash, target.idempotent_hash)
                AND ARRAY(SELECT a.grantee FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                    WHERE a.privilege_type = 'EXECUTE' AND NOT a.is_grantable AND a.grantor = p.proowner ORDER BY a.grantee)
                    = ARRAY(SELECT grantee FROM unnest(target.grantees) AS g(grantee) ORDER BY grantee)
                AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl, acldefault('f', p.proowner))) a
                    WHERE a.is_grantable OR a.grantor <> p.proowner OR a.privilege_type <> 'EXECUTE')) THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor function metadata, body or ACL: %.', target.oid::regprocedure
                USING ERRCODE = '42501';
        END IF;
    END LOOP;

    -- PostgreSQL 18 catalog fingerprints include ordered columns, exact CHECK/FK/constraint timing, and index definitions.
    FOR target IN SELECT * FROM (VALUES
        (audit_rel, '5a88ea301310e5d80a8e8697b6cdb3e3bcb51860eef5bf49a7d3aa0b5fd6de62',
            CASE WHEN installed THEN 'e9c2f7221ce9398ce87e43013a1768f4bc4112002f3bcfa1b9d0498a69e06a4f'
                ELSE '5acd5db8747e40f24f7d73046334ba3aec93589c25d1cd638658fd8449e09fab' END,
            '59764adc7b4e0666f22f1bce0df81aa542facd425f294c8a9d87bd8c76e846e1',
            CASE WHEN installed THEN 48 ELSE 44 END, CASE WHEN installed THEN 3 ELSE 2 END, true),
        (responsibility_rel, '7e74dc7eef77a40ce3d0fe207b44daf831566db0031e1fff5855a1670048e6cd',
            '2499237ae456c588ca8660e7fc1926c0fd98d3cce673506919b6317c2a71628d',
            '62a89de4792ba30f7c5b74d731c42000d1464cbc4374e3cbfe48c730fb09d408', 26, 2, true),
        (receipt_rel, '06e923061745fb863a7452175667f8bcfbf705be36176e78bf45ffa119f7a991',
            'b43d54fe47d53516bdd811fe432551a24c2f43d0f50a3a695cdcd96d96f4700d',
            'f0cb350a9b3d82eb64675f1ef85d2c937dd7b909b1acb5b05c8c1110c8971bda', 6, 3, installed)
    ) AS r(oid, columns_hash, constraints_hash, indexes_hash, fk_triggers, user_triggers, applies) WHERE r.applies LOOP
        IF NOT EXISTS (SELECT 1 FROM pg_class c WHERE c.oid = target.oid AND c.relowner = migrator AND c.relkind = 'r'
                AND c.relpersistence = 'p' AND c.relreplident = 'd'
                AND NOT (c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity))
            OR EXISTS (SELECT 1 FROM pg_inherits WHERE inhrelid = target.oid OR inhparent = target.oid)
            OR EXISTS (SELECT 1 FROM pg_policy WHERE polrelid = target.oid)
            OR EXISTS (SELECT 1 FROM pg_rewrite WHERE ev_class = target.oid)
            OR EXISTS (SELECT 1 FROM pg_depend d JOIN pg_rewrite r ON r.oid = d.objid
                WHERE d.classid = 'pg_rewrite'::regclass AND d.refclassid = 'pg_class'::regclass AND d.refobjid = target.oid)
            OR EXISTS (SELECT 1 FROM pg_publication_tables p
                WHERE p.schemaname = 'maintenance' AND to_regclass(format('%I.%I', p.schemaname, p.tablename)) = target.oid)
            OR (SELECT count(*) FROM pg_trigger t WHERE t.tgrelid = target.oid AND NOT t.tgisinternal) <> target.user_triggers
            OR (SELECT count(*) FROM pg_trigger t WHERE t.tgrelid = target.oid AND t.tgisinternal AND t.tgenabled = 'O') <> target.fk_triggers
            OR EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = target.oid AND t.tgisinternal AND t.tgenabled <> 'O') THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor table topology, owner or trigger mode: %.', target.oid::regclass
                USING ERRCODE = '42501';
        END IF;

        IF (SELECT encode(sha256(convert_to(string_agg(jsonb_build_array(a.attname::text,
                format_type(a.atttypid, a.atttypmod), a.attnotnull, a.attidentity::text, a.attgenerated::text,
                pg_get_expr(d.adbin, d.adrelid))::text, E'\n' ORDER BY a.attnum), 'UTF8')), 'hex')
            FROM pg_attribute a LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE a.attrelid = target.oid AND a.attnum > 0 AND NOT a.attisdropped) IS DISTINCT FROM target.columns_hash
            OR (SELECT encode(sha256(convert_to(string_agg(jsonb_build_array(c.conname::text, c.contype::text,
                    c.convalidated, c.conenforced, c.condeferrable, c.condeferred, pg_get_constraintdef(c.oid))::text,
                    E'\n' ORDER BY c.conname::text COLLATE "C"), 'UTF8')), 'hex')
                FROM pg_constraint c WHERE c.conrelid = target.oid) IS DISTINCT FROM target.constraints_hash
            OR (SELECT encode(sha256(convert_to(string_agg(jsonb_build_array(i.indisvalid, i.indisready, i.indislive,
                    pg_get_indexdef(i.indexrelid))::text, E'\n' ORDER BY pg_get_indexdef(i.indexrelid) COLLATE "C"), 'UTF8')), 'hex')
                FROM pg_index i WHERE i.indrelid = target.oid) IS DISTINCT FROM target.indexes_hash THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor columns, constraints or indexes: %.', target.oid::regclass
                USING ERRCODE = '42501';
        END IF;

        IF EXISTS (SELECT 1 FROM pg_class c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) a
                WHERE c.oid = target.oid AND (a.grantor <> migrator OR a.is_grantable OR NOT (a.grantee = migrator
                    OR (target.oid <> receipt_rel OR NOT installed) AND a.grantee = audit_writer AND a.privilege_type IN ('SELECT','INSERT'))))
            OR (target.oid IN (audit_rel, responsibility_rel) AND (NOT has_table_privilege(audit_writer, target.oid, 'SELECT')
                OR NOT has_table_privilege(audit_writer, target.oid, 'INSERT'))) THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor table-level ACL: %.', target.oid::regclass USING ERRCODE = '42501';
        END IF;

        IF EXISTS (SELECT 1 FROM pg_attribute c CROSS JOIN LATERAL aclexplode(c.attacl) a
                WHERE c.attrelid = target.oid AND (a.grantor <> migrator OR a.is_grantable OR NOT (installed AND (
                    (target.oid = receipt_rel AND ((a.grantee = append_owner AND a.privilege_type = 'SELECT')
                        OR (a.grantee = facade_owner AND a.privilege_type = 'INSERT')))
                    OR (target.oid = audit_rel AND a.grantee = append_owner
                        AND ((a.privilege_type = 'INSERT' AND c.attname = ANY(audit_insert_columns))
                            OR (a.privilege_type = 'SELECT' AND c.attname = ANY(audit_select_columns))))))))
            OR (installed AND target.oid = audit_rel AND EXISTS (SELECT 1 FROM pg_attribute c WHERE c.attrelid = target.oid
                AND c.attnum > 0 AND NOT c.attisdropped
                AND (has_column_privilege(append_owner, target.oid, c.attnum, 'SELECT') IS DISTINCT FROM (c.attname = ANY(audit_select_columns))
                    OR has_column_privilege(append_owner, target.oid, c.attnum, 'INSERT') IS DISTINCT FROM (c.attname = ANY(audit_insert_columns)))))
            OR (installed AND target.oid = receipt_rel AND EXISTS (SELECT 1 FROM pg_attribute c WHERE c.attrelid = target.oid
                AND c.attnum > 0 AND NOT c.attisdropped
                AND (NOT has_column_privilege(append_owner, target.oid, c.attnum, 'SELECT')
                    OR NOT has_column_privilege(facade_owner, target.oid, c.attnum, 'INSERT')))) THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor column ACL: %.', target.oid::regclass USING ERRCODE = '42501';
        END IF;
    END LOOP;

    IF NOT installed AND EXISTS (SELECT 1 FROM maintenance."AuditEvents" WHERE "EventKind" = 17) THEN
        RAISE EXCEPTION 'Unexpected historical kind-17 audit event before inventory read migration.' USING ERRCODE = '42501';
    END IF;

    FOR target IN SELECT * FROM (VALUES
        (audit_rel, 'audit_events_append_only', audit_guard, 58, 'O', false, NULL::text, true),
        (audit_rel, 'audit_events_insert', audit_guard, 7, 'O', false, NULL, true),
        (responsibility_rel, 'responsibilities_append_only', audit_guard, 58, 'O', false, NULL, true),
        (responsibility_rel, 'responsibilities_insert', audit_guard, 7, 'O', false, NULL, true),
        (audit_rel, 'inventory_read_audit_complete', complete_function, 5, 'A', true, 'WHEN ((new."EventKind" = 17))', installed),
        (receipt_rel, 'inventory_read_receipt_append_only', receipt_guard, 58, 'A', false, NULL, installed),
        (receipt_rel, 'inventory_read_receipt_insert', receipt_guard, 7, 'A', false, NULL, installed),
        (receipt_rel, 'inventory_read_receipt_complete', complete_function, 5, 'A', true, NULL, installed)
    ) AS t(relation, name, function_oid, trigger_type, mode, deferred, condition, applies) LOOP
        IF target.applies AND NOT EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = target.relation AND t.tgname = target.name
                AND t.tgfoid = target.function_oid AND t.tgtype = target.trigger_type AND t.tgenabled::text = target.mode
                AND t.tgdeferrable = target.deferred AND t.tginitdeferred = target.deferred
                AND (t.tgconstraint <> 0) = target.deferred AND NOT t.tgisinternal AND t.tgnargs = 0 AND t.tgattr::text = ''
                AND t.tgoldtable IS NULL AND t.tgnewtable IS NULL AND (
                    (target.condition IS NULL AND t.tgqual IS NULL)
                    OR position(target.condition || ' EXECUTE FUNCTION' IN pg_get_triggerdef(t.oid)) > 0))
            OR target.name LIKE 'inventory_read_%' AND EXISTS (SELECT 1 FROM pg_trigger t
                WHERE t.tgname = target.name AND (NOT target.applies OR t.tgrelid IS DISTINCT FROM target.relation)) THEN
            RAISE EXCEPTION 'Unexpected inventory read or predecessor trigger registration: %.', target.name USING ERRCODE = '42501';
        END IF;
    END LOOP;

    IF installed AND (NOT EXISTS (SELECT 1 FROM pg_sequence s JOIN pg_class c ON c.oid = s.seqrelid
            WHERE c.oid = nonce AND c.relkind = 'S' AND c.relpersistence = 'p' AND c.relowner = migrator
                AND s.seqtypid = 'bigint'::regtype AND s.seqstart = 1 AND s.seqincrement = 1 AND s.seqmin = 1
                AND s.seqmax = 9223372036854775807 AND s.seqcache = 1 AND NOT s.seqcycle)
        OR EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_class'::regclass AND d.objid = nonce AND d.deptype IN ('a','i'))
        OR NOT has_sequence_privilege(facade_owner, nonce, 'USAGE')
        OR EXISTS (SELECT 1 FROM pg_class c CROSS JOIN LATERAL aclexplode(coalesce(c.relacl, acldefault('s', c.relowner))) a
            WHERE c.oid = nonce AND (a.grantor <> migrator OR a.is_grantable OR NOT (a.grantee = migrator
                OR a.grantee = facade_owner AND a.privilege_type = 'USAGE')))) THEN
        RAISE EXCEPTION 'Unexpected inventory read nonce sequence metadata or ACL.' USING ERRCODE = '42501';
    END IF;

    FOREACH principal IN ARRAY ARRAY[append_owner, facade_owner] LOOP
        IF has_database_privilege(principal, current_database(), 'CREATE,TEMPORARY')
            OR EXISTS (SELECT 1 FROM pg_namespace n WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                AND (has_schema_privilege(principal, n.oid, 'CREATE,USAGE WITH GRANT OPTION')
                    OR n.nspname NOT IN ('public','maintenance') AND has_schema_privilege(principal, n.oid, 'USAGE')))
            OR EXISTS (SELECT 1 FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
                WHERE a.grantee = principal AND (NOT installed OR n.oid <> maintenance_schema OR a.grantor <> migrator
                    OR a.privilege_type <> 'USAGE' OR a.is_grantable))
            OR (SELECT count(*) FROM pg_namespace n CROSS JOIN LATERAL aclexplode(n.nspacl) a
                WHERE a.grantee = principal AND n.oid = maintenance_schema) <> (CASE WHEN installed THEN 1 ELSE 0 END)
            OR EXISTS (SELECT 1 FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
                WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema' AND p.prosecdef
                    AND NOT p.oid = ANY(array_remove(ARRAY[begin_actor, assert_actor, append_function, complete_function], NULL))
                    AND has_function_privilege(principal, p.oid, 'EXECUTE'))
            OR EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
                WHERE n.nspname !~ '^pg_' AND n.nspname <> 'information_schema'
                    AND NOT c.oid = ANY(array_remove(ARRAY[audit_rel, responsibility_rel, receipt_rel, nonce], NULL))
                    AND CASE WHEN c.relkind = 'S' THEN has_sequence_privilege(principal, c.oid, 'USAGE,SELECT,UPDATE')
                        WHEN c.relkind IN ('r','p','v','m','f') THEN
                            has_table_privilege(principal, c.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER,MAINTAIN')
                                OR has_any_column_privilege(principal, c.oid, 'SELECT,INSERT,UPDATE,REFERENCES')
                        ELSE false END) THEN
            RAISE EXCEPTION 'Unexpected effective inventory read owner access: %.', principal::regrole USING ERRCODE = '42501';
        END IF;
    END LOOP;

    IF EXISTS (SELECT 1 FROM pg_shdepend d WHERE d.refclassid = 'pg_authid'::regclass
        AND d.refobjid IN (append_owner, facade_owner) AND d.dbid IN (0, database_oid)
        AND NOT coalesce(installed AND d.dbid = database_oid AND (
            d.classid = 'pg_namespace'::regclass AND d.objid = maintenance_schema AND d.deptype = 'a'
            OR d.classid = 'pg_proc'::regclass AND (
                d.deptype = 'o' AND d.refobjid = append_owner AND d.objid IN (append_function, complete_function)
                OR d.deptype = 'a' AND (d.objid = assert_actor OR d.refobjid = facade_owner AND d.objid IN (begin_actor, append_function)))
            OR d.classid = 'pg_class'::regclass AND d.deptype = 'a' AND (
                d.objsubid > 0 AND (d.objid = receipt_rel OR d.refobjid = append_owner AND d.objid = audit_rel)
                OR d.objsubid = 0 AND d.refobjid = facade_owner AND d.objid = nonce)), false)) THEN
        RAISE EXCEPTION 'Unexpected inventory read owner object ownership or ACL dependency.' USING ERRCODE = '42501';
    END IF;
END;
$inventory_read_catalog$;
