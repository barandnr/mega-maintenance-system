-- Synthetic fixture only. The runner requires a new loopback PostgreSQL 18 cluster.
DO $isolation$
BEGIN
    IF current_database() <> 'mega_c1_c1a_spike_tests' OR current_user <> 'spike_test_admin'
        OR inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet
        OR current_setting('server_version_num')::integer / 10000 <> 18
        OR coalesce((
            SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()
        ), '') !~ '^synthetic-c1-c1a-[a-f0-9]{32}$' THEN
        RAISE EXCEPTION 'Isolated PostgreSQL spike database required.';
    END IF;
END
$isolation$;

CREATE ROLE spike_runtime LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE spike_state_owner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE spike_read_owner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE spike_audit_owner NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;
CREATE ROLE spike_reader_without_lock NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION NOBYPASSRLS;

REVOKE ALL ON DATABASE mega_c1_c1a_spike_tests FROM PUBLIC;
GRANT CONNECT ON DATABASE mega_c1_c1a_spike_tests TO spike_runtime;
REVOKE ALL ON SCHEMA public FROM PUBLIC;

CREATE SCHEMA spike_data;
CREATE SCHEMA spike_private;
CREATE SCHEMA spike_access;
CREATE SCHEMA spike_crypto;
CREATE EXTENSION pgcrypto WITH SCHEMA spike_crypto;
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA spike_crypto FROM PUBLIC;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;

CREATE TABLE spike_data.accounts (
    id uuid PRIMARY KEY,
    kind integer NOT NULL,
    active boolean NOT NULL,
    mfa_enabled boolean NOT NULL,
    stamp text NOT NULL,
    lock_slot integer NOT NULL DEFAULT 0
);
CREATE TABLE spike_data.sessions (
    id uuid PRIMARY KEY,
    account_id uuid NOT NULL REFERENCES spike_data.accounts(id),
    stamp text NOT NULL,
    revoked boolean NOT NULL,
    idle_expires timestamptz NOT NULL,
    absolute_expires timestamptz NOT NULL,
    lock_slot integer NOT NULL DEFAULT 0
);
CREATE TABLE spike_data.memberships (
    account_id uuid PRIMARY KEY REFERENCES spike_data.accounts(id),
    organization_id uuid NOT NULL,
    revoked boolean NOT NULL DEFAULT false,
    lock_slot integer NOT NULL DEFAULT 0
);
CREATE TABLE spike_data.associations (
    id uuid PRIMARY KEY,
    organization_id uuid NOT NULL,
    terminal_id uuid NOT NULL,
    active boolean NOT NULL DEFAULT true,
    lock_slot integer NOT NULL DEFAULT 0,
    UNIQUE (id, organization_id, terminal_id)
);
CREATE TABLE spike_data.proofs (
    association_id uuid PRIMARY KEY,
    organization_id uuid NOT NULL,
    terminal_id uuid NOT NULL,
    valid boolean NOT NULL DEFAULT true,
    lock_slot integer NOT NULL DEFAULT 0,
    FOREIGN KEY (association_id, organization_id, terminal_id)
        REFERENCES spike_data.associations(id, organization_id, terminal_id)
);
CREATE TABLE spike_data.assets (
    id uuid PRIMARY KEY,
    terminal_id uuid NOT NULL,
    display_name text NOT NULL,
    private_label text NOT NULL
);
CREATE TABLE spike_data.grants (
    id uuid PRIMARY KEY,
    account_id uuid NOT NULL REFERENCES spike_data.accounts(id),
    association_id uuid NOT NULL REFERENCES spike_data.associations(id),
    asset_id uuid NOT NULL REFERENCES spike_data.assets(id),
    operation text NOT NULL,
    revoked boolean NOT NULL DEFAULT false,
    lock_slot integer NOT NULL DEFAULT 0,
    UNIQUE (account_id, association_id, operation)
);

CREATE TABLE spike_data.verifier_key (
    id integer PRIMARY KEY CHECK (id = 1),
    secret bytea NOT NULL CHECK (octet_length(secret) = 32)
);
CREATE TABLE spike_data.challenges (
    id uuid PRIMARY KEY,
    transaction_id xid8 NOT NULL,
    backend_id integer NOT NULL,
    deadline timestamptz NOT NULL,
    consumed boolean NOT NULL DEFAULT false,
    UNIQUE (transaction_id, backend_id)
);

CREATE TABLE spike_data.audit_control (
    association_id uuid PRIMARY KEY REFERENCES spike_data.associations(id),
    mode text NOT NULL CHECK (mode IN ('ok', 'immediate', 'deferred'))
);
CREATE TABLE spike_data.audit_gate (id integer PRIMARY KEY);
CREATE TABLE spike_data.audit_events (
    account_id uuid NOT NULL REFERENCES spike_data.accounts(id),
    association_id uuid NOT NULL REFERENCES spike_data.associations(id),
    row_count bigint NOT NULL CHECK (row_count >= 0),
    gate_id integer NOT NULL REFERENCES spike_data.audit_gate(id) DEFERRABLE INITIALLY DEFERRED,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE FUNCTION spike_private.immutable_lock_slot() RETURNS trigger
LANGUAGE plpgsql SET search_path = pg_catalog, pg_temp AS $function$
BEGIN
    RAISE EXCEPTION 'Synthetic lock slot is immutable.' USING ERRCODE = '42501';
END
$function$;

CREATE TRIGGER accounts_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.accounts
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();
CREATE TRIGGER sessions_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.sessions
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();
CREATE TRIGGER memberships_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.memberships
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();
CREATE TRIGGER associations_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.associations
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();
CREATE TRIGGER proofs_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.proofs
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();
CREATE TRIGGER grants_lock_slot BEFORE UPDATE OF lock_slot ON spike_data.grants
    FOR EACH STATEMENT EXECUTE FUNCTION spike_private.immutable_lock_slot();

CREATE FUNCTION spike_access.open_read() RETURNS uuid
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
DECLARE challenge uuid := gen_random_uuid();
BEGIN
    INSERT INTO spike_data.challenges (id, transaction_id, backend_id, deadline)
    VALUES (challenge, pg_current_xact_id(), pg_backend_pid(), clock_timestamp() + interval '30 seconds');
    RETURN challenge;
END
$function$;

CREATE FUNCTION spike_private.consume(
    challenge uuid, account uuid, session_id uuid, association uuid,
    operation text, projection text, expires bigint, supplied bytea
) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
DECLARE
    key_bytes bytea;
    payload text;
    expected bytea;
    comparison_key bytea;
    observed bigint := floor(extract(epoch FROM clock_timestamp()))::bigint;
BEGIN
    IF challenge IS NULL OR account IS NULL OR session_id IS NULL OR association IS NULL
        OR operation IS DISTINCT FROM 'customer.inventory.read'
        OR projection IS DISTINCT FROM 'current-minimum'
        OR expires IS NULL OR expires <= observed OR expires > observed + 30
        OR octet_length(supplied) IS DISTINCT FROM 32 THEN
        RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501';
    END IF;

    SELECT secret INTO STRICT key_bytes FROM spike_data.verifier_key WHERE id = 1;
    payload := concat_ws('|', 'c1-c1a-v1', challenge, account, session_id, association, operation, projection, expires);
    expected := spike_crypto.hmac(convert_to(payload, 'UTF8'), key_bytes, 'sha256');
    -- Blind both equal-length tags before comparing. This is not a timing certification.
    comparison_key := spike_crypto.gen_random_bytes(32);
    IF spike_crypto.hmac(expected, comparison_key, 'sha256')
        <> spike_crypto.hmac(supplied, comparison_key, 'sha256') THEN
        RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501';
    END IF;

    UPDATE spike_data.challenges SET consumed = true
    WHERE id = challenge AND NOT consumed
        AND transaction_id = pg_current_xact_id() AND backend_id = pg_backend_pid()
        AND deadline > clock_timestamp();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501';
    END IF;
END
$function$;

CREATE FUNCTION spike_private.append_read(account uuid, association uuid, matches bigint) RETURNS void
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
DECLARE audit_mode text;
BEGIN
    SELECT mode INTO STRICT audit_mode FROM spike_data.audit_control WHERE association_id = association;
    IF audit_mode = 'immediate' THEN
        RAISE EXCEPTION 'Synthetic audit fault.' USING ERRCODE = '23514';
    END IF;
    INSERT INTO spike_data.audit_events (account_id, association_id, row_count, gate_id)
    VALUES (account, association, matches, CASE WHEN audit_mode = 'deferred' THEN 2 ELSE 1 END);
END
$function$;

CREATE FUNCTION spike_access.read_current(
    challenge uuid, account uuid, session_id uuid, association uuid,
    operation text, projection text, expires bigint, supplied bytea
) RETURNS TABLE (asset_id uuid, display_name text)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $function$
DECLARE
    current_stamp text;
    organization uuid;
    terminal uuid;
    exact_asset uuid;
    matches bigint;
BEGIN
    PERFORM spike_private.consume(challenge, account, session_id, association, operation, projection, expires, supplied);

    SELECT a.stamp INTO current_stamp FROM spike_data.accounts a
    WHERE a.id = account AND a.kind = 2 AND a.active AND NOT a.mfa_enabled FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    PERFORM 1 FROM spike_data.sessions s
    WHERE s.id = session_id AND s.account_id = account AND s.stamp = current_stamp AND NOT s.revoked
        AND s.idle_expires > clock_timestamp() AND s.absolute_expires > clock_timestamp() FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    SELECT m.organization_id INTO organization FROM spike_data.memberships m
    WHERE m.account_id = account AND NOT m.revoked FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    SELECT s.terminal_id INTO terminal FROM spike_data.associations s
    WHERE s.id = association AND s.organization_id = organization AND s.active FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    PERFORM 1 FROM spike_data.proofs p
    WHERE p.association_id = association AND p.organization_id = organization AND p.terminal_id = terminal
        AND p.valid FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    SELECT g.asset_id INTO exact_asset FROM spike_data.grants g
    WHERE g.account_id = account AND g.association_id = association AND g.operation = read_current.operation
        AND NOT g.revoked FOR SHARE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501'; END IF;

    -- Recheck fixed time bounds after any lock waits. Revocation is serialized by the held row locks.
    IF expires <= floor(extract(epoch FROM clock_timestamp()))::bigint OR NOT EXISTS (
        SELECT 1 FROM spike_data.sessions s WHERE s.id = session_id
            AND s.idle_expires > clock_timestamp() AND s.absolute_expires > clock_timestamp()) THEN
        RAISE EXCEPTION 'Read denied.' USING ERRCODE = '42501';
    END IF;
    RETURN QUERY
        SELECT a.id, a.display_name FROM spike_data.assets a
        WHERE a.id = exact_asset AND a.terminal_id = terminal;
    GET DIAGNOSTICS matches = ROW_COUNT;
    PERFORM spike_private.append_read(account, association, matches);
END
$function$;

ALTER FUNCTION spike_access.open_read() OWNER TO spike_state_owner;
ALTER FUNCTION spike_private.consume(uuid,uuid,uuid,uuid,text,text,bigint,bytea) OWNER TO spike_state_owner;
ALTER FUNCTION spike_access.read_current(uuid,uuid,uuid,uuid,text,text,bigint,bytea) OWNER TO spike_read_owner;
ALTER FUNCTION spike_private.append_read(uuid,uuid,bigint) OWNER TO spike_audit_owner;

REVOKE ALL ON ALL FUNCTIONS IN SCHEMA spike_access, spike_private FROM PUBLIC;
GRANT USAGE ON SCHEMA spike_access TO spike_runtime;
GRANT EXECUTE ON FUNCTION spike_access.open_read(),
    spike_access.read_current(uuid,uuid,uuid,uuid,text,text,bigint,bytea) TO spike_runtime;

GRANT USAGE ON SCHEMA spike_data, spike_crypto TO spike_state_owner;
GRANT SELECT (id, secret) ON spike_data.verifier_key TO spike_state_owner;
GRANT INSERT (id, transaction_id, backend_id, deadline), SELECT (id, transaction_id, backend_id, deadline, consumed),
    UPDATE (consumed) ON spike_data.challenges TO spike_state_owner;
GRANT EXECUTE ON FUNCTION spike_crypto.hmac(bytea,bytea,text), spike_crypto.gen_random_bytes(integer) TO spike_state_owner;

GRANT USAGE ON SCHEMA spike_data, spike_private TO spike_read_owner;
GRANT EXECUTE ON FUNCTION spike_private.consume(uuid,uuid,uuid,uuid,text,text,bigint,bytea),
    spike_private.append_read(uuid,uuid,bigint) TO spike_read_owner;
GRANT SELECT (id, kind, active, mfa_enabled, stamp), UPDATE (lock_slot) ON spike_data.accounts TO spike_read_owner;
GRANT SELECT (id, account_id, stamp, revoked, idle_expires, absolute_expires),
    UPDATE (lock_slot) ON spike_data.sessions TO spike_read_owner;
GRANT SELECT (account_id, organization_id, revoked), UPDATE (lock_slot) ON spike_data.memberships TO spike_read_owner;
GRANT SELECT (id, organization_id, terminal_id, active), UPDATE (lock_slot) ON spike_data.associations TO spike_read_owner;
GRANT SELECT (association_id, organization_id, terminal_id, valid), UPDATE (lock_slot) ON spike_data.proofs TO spike_read_owner;
GRANT SELECT (account_id, association_id, asset_id, operation, revoked), UPDATE (lock_slot) ON spike_data.grants TO spike_read_owner;
GRANT SELECT (id, terminal_id, display_name) ON spike_data.assets TO spike_read_owner;

GRANT USAGE ON SCHEMA spike_data TO spike_audit_owner, spike_reader_without_lock;
GRANT SELECT (association_id, mode) ON spike_data.audit_control TO spike_audit_owner;
GRANT INSERT (account_id, association_id, row_count, gate_id) ON spike_data.audit_events TO spike_audit_owner;
GRANT SELECT (id) ON spike_data.accounts TO spike_reader_without_lock;

INSERT INTO spike_data.accounts (id, kind, active, mfa_enabled, stamp) VALUES
    ('10000000-0000-0000-0000-000000000001', 2, true, false, 'stamp-x'),
    ('10000000-0000-0000-0000-000000000002', 2, true, false, 'stamp-y');
INSERT INTO spike_data.sessions (id, account_id, stamp, revoked, idle_expires, absolute_expires) VALUES
    ('20000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000001',
        'stamp-x', false, clock_timestamp() + interval '5 minutes', clock_timestamp() + interval '15 minutes'),
    ('20000000-0000-0000-0000-000000000002', '10000000-0000-0000-0000-000000000002',
        'stamp-y', false, clock_timestamp() + interval '5 minutes', clock_timestamp() + interval '15 minutes');
INSERT INTO spike_data.memberships (account_id, organization_id) VALUES
    ('10000000-0000-0000-0000-000000000001', '40000000-0000-0000-0000-000000000001'),
    ('10000000-0000-0000-0000-000000000002', '40000000-0000-0000-0000-000000000002');
INSERT INTO spike_data.associations (id, organization_id, terminal_id) VALUES
    ('30000000-0000-0000-0000-000000000001', '40000000-0000-0000-0000-000000000001', '50000000-0000-0000-0000-000000000001'),
    ('30000000-0000-0000-0000-000000000002', '40000000-0000-0000-0000-000000000002', '50000000-0000-0000-0000-000000000001');
INSERT INTO spike_data.proofs (association_id, organization_id, terminal_id)
    SELECT id, organization_id, terminal_id FROM spike_data.associations;
INSERT INTO spike_data.assets VALUES
    ('60000000-0000-0000-0000-000000000001', '50000000-0000-0000-0000-000000000001', 'Synthetic X display', 'Synthetic private X'),
    ('60000000-0000-0000-0000-000000000002', '50000000-0000-0000-0000-000000000001', 'Synthetic Y display', 'Synthetic private Y');
INSERT INTO spike_data.grants (id, account_id, association_id, asset_id, operation) VALUES
    ('70000000-0000-0000-0000-000000000001', '10000000-0000-0000-0000-000000000001',
        '30000000-0000-0000-0000-000000000001', '60000000-0000-0000-0000-000000000001', 'customer.inventory.read'),
    ('70000000-0000-0000-0000-000000000002', '10000000-0000-0000-0000-000000000002',
        '30000000-0000-0000-0000-000000000002', '60000000-0000-0000-0000-000000000002', 'customer.inventory.read');
INSERT INTO spike_data.audit_control (association_id, mode) SELECT id, 'ok' FROM spike_data.associations;
INSERT INTO spike_data.audit_gate VALUES (1);
