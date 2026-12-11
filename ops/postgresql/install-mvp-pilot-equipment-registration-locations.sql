-- Run on the offline pilot after D.3.2. Runtime can execute only the scoped lookup.
BEGIN ISOLATION LEVEL READ COMMITTED;
SET LOCAL search_path = pg_catalog, pg_temp;
SET LOCAL lock_timeout = '3s';
SET LOCAL statement_timeout = '20s';

DO $target$
BEGIN
    IF current_database() <> 'mega_mvp_pilot' OR current_user <> 'mega_pilot_admin' OR current_user <> session_user
        OR inet_server_addr() IS NOT NULL OR inet_client_addr() IS NOT NULL OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR (SELECT system_identifier FROM pg_control_system()) <> 7717653298606258208
        OR NOT EXISTS (SELECT 1 FROM mvp_pilot_migrations.history WHERE migration_id='pilot-d32-equipment-registration-v1')
        OR NOT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_roles r ON r.oid=p.proowner
            WHERE p.oid=to_regprocedure('mvp_equipment_registration.register(uuid,uuid,uuid,uuid,bytea,bytea,uuid,text,text,text,text,smallint)')
            AND p.prosecdef AND r.rolname='mega_mvp_equipment_executor' AND NOT r.rolcanlogin)
        OR pg_has_role('mega_app_runtime','mega_mvp_equipment_executor','MEMBER') THEN
        RAISE EXCEPTION 'The isolated D.3.2 pilot and its restricted executor are required.' USING ERRCODE='42501';
    END IF;
END;
$target$;

GRANT SELECT ("Id","DisplayName") ON maintenance."Terminals" TO mega_mvp_equipment_executor;
GRANT SELECT ("Id","TerminalId","DisplayName") ON maintenance."Locations" TO mega_mvp_equipment_executor;

CREATE FUNCTION mvp_equipment_registration.available_locations(p_account uuid, p_session uuid)
RETURNS TABLE(terminal_id uuid, terminal_name text, location_id uuid, location_name text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $locations$
DECLARE
    proof maintenance."AuditEvents"%ROWTYPE;
BEGIN
    IF current_database()<>'mega_mvp_pilot' OR session_user<>'mega_app_runtime'
        OR current_setting('transaction_isolation')<>'read committed' THEN
        RAISE EXCEPTION 'Restricted pilot runtime and READ COMMITTED required.' USING ERRCODE='42501';
    END IF;

    PERFORM pg_advisory_xact_lock(670218, 1);
    PERFORM maintenance.record_audit_begin_actor(p_account,p_session);
    proof:=maintenance.record_audit_assert_actor();

    -- Mirror register's exact live grant predicate. The write rechecks it in its own transaction.
    RETURN QUERY
    SELECT t."Id", t."DisplayName", l."Id", l."DisplayName"
    FROM mvp_pilot_authority.equipment_registration e
    JOIN maintenance."AccountTerminalGrants" g ON g."Id"=e.registrar_grant_id
    JOIN maintenance."AccountPermissionGrants" p ON p."Id"=e.write_permission_id AND p."TerminalGrantId"=g."Id"
    JOIN maintenance."Terminals" t ON t."Id"=e.terminal_id
    JOIN maintenance."Locations" l ON l."Id"=e.location_id AND l."TerminalId"=e.terminal_id
    WHERE e.registrar_id=proof."ActorAccountId" AND g."AccountId"=proof."ActorAccountId"
        AND g."TerminalId"=e.terminal_id AND g."AccountKind"=1 AND g."RoleCode"=5 AND g."AccessMode"=1
        AND p."OperationKey"='personnel.asset.create-and-install'
        AND p."ResourceSelectorKind"=2 AND p."ResourceKind"=2 AND p."ResourceId"=e.location_id AND NOT p."MayDelegate"
        AND maintenance.authority_permission_live(p."Id")
    ORDER BY t."DisplayName", l."DisplayName", l."Id";
END;
$locations$;

REVOKE ALL ON FUNCTION mvp_equipment_registration.available_locations(uuid,uuid) FROM PUBLIC;
ALTER FUNCTION mvp_equipment_registration.available_locations(uuid,uuid) OWNER TO mega_mvp_equipment_executor;
GRANT EXECUTE ON FUNCTION mvp_equipment_registration.available_locations(uuid,uuid) TO mega_app_runtime;
INSERT INTO mvp_pilot_migrations.history (migration_id) VALUES ('pilot-d33-registration-locations-v1');
COMMIT;
