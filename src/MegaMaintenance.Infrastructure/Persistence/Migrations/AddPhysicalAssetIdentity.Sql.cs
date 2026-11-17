namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddPhysicalAssetIdentity
{
    private const string GuardsAndPrivileges = """
        CREATE FUNCTION maintenance.physical_assets_reject_mutation() RETURNS trigger
        LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $guard$
        BEGIN
            RAISE EXCEPTION 'Physical asset records cannot be updated, deleted or truncated without an approved revision plan.'
                USING ERRCODE = '42501';
        END;
        $guard$;
        REVOKE ALL ON FUNCTION maintenance.physical_assets_reject_mutation() FROM PUBLIC;

        CREATE TRIGGER physical_assets_immutable
        BEFORE UPDATE OR DELETE OR TRUNCATE ON maintenance."PhysicalAssets"
        FOR EACH STATEMENT EXECUTE FUNCTION maintenance.physical_assets_reject_mutation();

        -- Do not silently accept grants inherited from operator default privileges.
        -- Fail the entire transactional migration rather than granting any runtime access.
        DO $acl$
        BEGIN
            IF EXISTS (
                SELECT 1 FROM pg_class c
                CROSS JOIN LATERAL aclexplode(COALESCE(c.relacl, acldefault('r',c.relowner))) a
                WHERE c.oid = 'maintenance."PhysicalAssets"'::regclass AND a.grantee <> c.relowner
            ) OR EXISTS (
                SELECT 1 FROM pg_proc p
                CROSS JOIN LATERAL aclexplode(COALESCE(p.proacl, acldefault('f',p.proowner))) a
                WHERE p.oid = 'maintenance.physical_assets_reject_mutation()'::regprocedure AND a.grantee <> p.proowner
            ) THEN
                RAISE EXCEPTION 'Unexpected physical asset privileges; operator review required.' USING ERRCODE = '42501';
            END IF;
        END;
        $acl$;
        """;
}
