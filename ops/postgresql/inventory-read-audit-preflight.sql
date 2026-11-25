-- Exact history and ownership-window assertions for EF before DDL and for the operator verifier.
DO $inventory_read_preflight$
DECLARE
    migration_id CONSTANT text := '20261125123000_AddProtectedInventoryReadAudit';
    identity_migrations CONSTANT text[] := ARRAY['20261116055710_InitialIdentityStorage', '20261116074553_AddUserSessions'];
    maintenance_migrations CONSTANT text[] := ARRAY[
        '20261116115544_InitialMaintenanceCore',
        '20261116132335_AddTerminalLocations',
        '20261117053448_AddLocationHistory',
        '20261117072527_AddPhysicalAssetIdentity',
        '20261117084707_AddFunctionalPositionRevisions',
        '20261117124406_AddAssetInstallationHistory',
        '20261118063039_AddRecordResponsibilityAudit',
        '20261118110508_SeparateRecordAuditRuntime',
        '20261118130110_EnforceRecordAuditMembership',
        '20261119105238_AddAuthorityFoundation',
        '20261123141000_AddAuthorizationLockInfrastructure'
    ];
    append_owner oid := to_regrole('mega_inventory_read_append_owner');
    migrator oid := current_user::regrole;
    identity_history oid := to_regclass('public."__EFMigrationsHistory"');
    maintenance_history oid := to_regclass('maintenance."__EFMigrationsHistory"');
    installed boolean := to_regclass('maintenance."InventoryReadAuditDetails"') IS NOT NULL;
BEGIN
    IF current_user <> session_user OR NOT EXISTS (SELECT 1 FROM pg_roles WHERE oid = migrator AND rolcanlogin
        AND NOT (rolsuper OR rolcreaterole OR rolreplication OR rolbypassrls)) THEN
        RAISE EXCEPTION 'Connect directly as the restricted audit DDL login.' USING ERRCODE = '42501';
    END IF;
    IF identity_history IS NULL OR maintenance_history IS NULL THEN
        RAISE EXCEPTION 'Inventory read audit requires separate Identity and Maintenance migration histories.' USING ERRCODE = '23514';
    END IF;
    IF (SELECT count(*) FROM pg_class c WHERE c.oid IN (identity_history, maintenance_history)
        AND c.relowner = migrator AND c.relkind = 'r' AND c.relpersistence = 'p' AND c.relreplident = 'd'
        AND NOT (c.relispartition OR c.relrowsecurity OR c.relforcerowsecurity)
        AND NOT EXISTS (SELECT 1 FROM pg_inherits i WHERE i.inhrelid = c.oid OR i.inhparent = c.oid)
        AND NOT EXISTS (SELECT 1 FROM pg_policy p WHERE p.polrelid = c.oid)
        AND NOT EXISTS (SELECT 1 FROM pg_rewrite r WHERE r.ev_class = c.oid)
        AND NOT EXISTS (SELECT 1 FROM pg_trigger t WHERE t.tgrelid = c.oid)
        AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(c.relacl, acldefault('r', c.relowner))) a WHERE a.grantee <> migrator)
        AND (SELECT count(*) FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attnum > 0) = 2
        AND (SELECT count(*) FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attnum > 0
            AND NOT (a.attisdropped OR a.atthasdef) AND a.attnotnull AND a.attidentity = '' AND a.attgenerated = '' AND (
                a.attnum = 1 AND a.attname = 'MigrationId' AND format_type(a.atttypid, a.atttypmod) = 'character varying(150)'
                OR a.attnum = 2 AND a.attname = 'ProductVersion' AND format_type(a.atttypid, a.atttypmod) = 'character varying(32)')
            AND NOT EXISTS (SELECT 1 FROM aclexplode(a.attacl) acl WHERE acl.grantee <> migrator)) = 2
        AND (SELECT count(*) FROM pg_index i WHERE i.indrelid = c.oid) = 1
        AND EXISTS (SELECT 1 FROM pg_constraint pk JOIN pg_index i ON i.indexrelid = pk.conindid
            WHERE pk.conrelid = c.oid AND pk.contype = 'p' AND pk.conkey = ARRAY[1::smallint]
                AND i.indisready AND i.indisvalid AND i.indislive)
        AND ARRAY(SELECT pg_get_constraintdef(k.oid) FROM pg_constraint k
            WHERE k.conrelid = c.oid AND k.convalidated AND k.conenforced AND NOT (k.condeferrable OR k.condeferred)
            ORDER BY pg_get_constraintdef(k.oid) COLLATE "C")
            = ARRAY['NOT NULL "MigrationId"', 'NOT NULL "ProductVersion"', 'PRIMARY KEY ("MigrationId")']
        AND (SELECT count(*) FROM pg_constraint k WHERE k.conrelid = c.oid) = 3) <> 2 THEN
        RAISE EXCEPTION 'Unexpected Identity or Maintenance history owner, topology, columns, constraints or ACL.' USING ERRCODE = '42501';
    END IF;

    IF (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C")
            FROM public."__EFMigrationsHistory") IS DISTINCT FROM identity_migrations
        OR (SELECT array_agg("MigrationId"::text ORDER BY "MigrationId" COLLATE "C")
            FROM maintenance."__EFMigrationsHistory") IS DISTINCT FROM
            (CASE WHEN installed THEN array_append(maintenance_migrations, migration_id) ELSE maintenance_migrations END) THEN
        RAISE EXCEPTION 'Inventory read schema and separate Identity and Maintenance migration histories disagree.'
            USING ERRCODE = '23514';
    END IF;
    IF to_regprocedure('maintenance.c1_reject_authorization_lock_update()') IS NULL THEN
        RAISE EXCEPTION 'Inventory read audit requires the installed C2a catalog.' USING ERRCODE = '42501';
    END IF;

    IF installed AND EXISTS (SELECT 1 FROM pg_auth_members WHERE roleid = append_owner) THEN
        RAISE EXCEPTION 'Close the temporary inventory read role window before certifying the installed schema.'
            USING ERRCODE = '42501';
    ELSIF NOT installed AND NOT EXISTS (SELECT 1 FROM pg_auth_members m JOIN pg_roles g ON g.oid = m.grantor
        WHERE m.roleid = append_owner AND m.member = migrator AND g.rolsuper AND g.rolcanlogin
            AND m.set_option AND NOT (m.inherit_option OR m.admin_option)) THEN
        RAISE EXCEPTION 'Prepare the isolated SET-only inventory read ownership transfer window before applying the migration.'
            USING ERRCODE = '42501';
    END IF;
END;
$inventory_read_preflight$;
