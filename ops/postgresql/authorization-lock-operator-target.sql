-- Run before role preparation or history verification in the operator transaction.
DO $operator_target$
DECLARE
    isolated_fixture boolean;
BEGIN
    -- The opt-in CI fixture reaches PostgreSQL through a locally published Docker port.
    SELECT d.datname ~ '^mega_history_[a-f0-9]{32}_tests$'
        AND shobj_description(d.oid, 'pg_database') = 'mega-c1-c2a-isolated-pg18-fixture'
    INTO isolated_fixture FROM pg_database d WHERE d.datname = current_database();

    IF current_setting('server_version_num')::integer / 10000 <> 18
        OR pg_is_in_recovery()
        OR right(current_database(), 6) <> '_tests'
        OR NOT (coalesce(isolated_fixture, false) OR coalesce(
            (inet_server_addr() <<= '127.0.0.0/8'::inet OR inet_server_addr() = '::1'::inet)
            AND (inet_client_addr() <<= '127.0.0.0/8'::inet OR inet_client_addr() = '::1'::inet), false)) THEN
        RAISE EXCEPTION 'Authorization lock operator scripts require an isolated PostgreSQL 18 primary and a _tests database on TCP loopback or in the marked CI fixture.'
            USING ERRCODE = '42501';
    END IF;
END;
$operator_target$;
