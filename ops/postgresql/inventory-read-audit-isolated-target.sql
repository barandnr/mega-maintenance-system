-- Run inside a transaction with search_path = pg_catalog, pg_temp.
DO $inventory_read_target$
DECLARE
    fixture_marker text;
    loopback boolean := coalesce(
        (inet_server_addr() <<= '127.0.0.0/8'::inet OR inet_server_addr() = '::1'::inet)
        AND (inet_client_addr() <<= '127.0.0.0/8'::inet OR inet_client_addr() = '::1'::inet), false);
BEGIN
    SELECT shobj_description(oid, 'pg_database') INTO fixture_marker
    FROM pg_database WHERE datname = current_database();

    -- The existing generated C2a fixture is also used through a locally published CI container port.
    IF current_setting('server_version_num')::integer / 10000 <> 18 OR pg_is_in_recovery()
        OR current_setting('session_replication_role') <> 'origin'
        OR current_database() !~ '^[a-z0-9_]+_tests$'
        OR NOT coalesce((loopback AND fixture_marker = 'mega-c1-c2b-isolated-pg18-fixture')
            OR (current_database() ~ '^mega_history_[a-f0-9]{32}_tests$'
                AND fixture_marker = 'mega-c1-c2a-isolated-pg18-fixture'), false) THEN
        RAISE EXCEPTION 'Inventory read audit requires an explicitly marked isolated PostgreSQL 18 primary in origin mode.'
            USING ERRCODE = '42501';
    END IF;
END;
$inventory_read_target$;
