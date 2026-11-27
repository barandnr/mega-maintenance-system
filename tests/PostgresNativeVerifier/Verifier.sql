-- Bootstrap runs this fixture in one transaction on the attested disposable test database.
SET LOCAL search_path TO pg_catalog, pg_temp;

CREATE SCHEMA c3a2b_private AUTHORIZATION c3a2b_owner;
CREATE SCHEMA c3a2b_api AUTHORIZATION c3a2b_owner;
REVOKE ALL ON SCHEMA c3a2b_private, c3a2b_api FROM PUBLIC;

GRANT USAGE ON SCHEMA c3a2b_crypto, c3a2b_native TO c3a2b_owner;
GRANT EXECUTE ON FUNCTION c3a2b_crypto.digest(bytea, text),
    c3a2b_crypto.hmac(bytea, bytea, text), c3a2b_native.equal_tag(bytea, bytea) TO c3a2b_owner;

SET LOCAL ROLE c3a2b_owner;
ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;

CREATE FUNCTION c3a2b_private.nil_uuid() RETURNS uuid
LANGUAGE sql IMMUTABLE PARALLEL SAFE SET search_path TO pg_catalog, pg_temp
RETURN '00000000-0000-0000-0000-000000000000'::uuid;

CREATE TABLE c3a2b_private.keys (
    key_id uuid PRIMARY KEY CHECK (key_id <> c3a2b_private.nil_uuid()),
    audience uuid NOT NULL,
    epoch uuid NOT NULL,
    key_bytes bytea NOT NULL CHECK (pg_catalog.octet_length(key_bytes) = 32),
    status text COLLATE pg_catalog."C" NOT NULL CHECK (status IN ('active', 'disabled', 'retired')),
    not_before timestamptz NOT NULL CHECK (pg_catalog.isfinite(not_before)),
    expires_at timestamptz NOT NULL CHECK (pg_catalog.isfinite(expires_at)),
    CHECK (not_before < expires_at)
);

CREATE TABLE c3a2b_private.actor_sessions (
    login_role name PRIMARY KEY CHECK (login_role IN ('c3a2b_executor', 'c3a2b_history')),
    executor_id uuid NOT NULL CHECK (executor_id <> c3a2b_private.nil_uuid()),
    account_id uuid NOT NULL CHECK (account_id <> c3a2b_private.nil_uuid()),
    session_id uuid NOT NULL CHECK (session_id <> c3a2b_private.nil_uuid()),
    terminal_id uuid NOT NULL CHECK (terminal_id <> c3a2b_private.nil_uuid()),
    organization_id uuid CHECK (organization_id <> c3a2b_private.nil_uuid()),
    association_id uuid CHECK (association_id <> c3a2b_private.nil_uuid()),
    active boolean NOT NULL,
    expires_at timestamptz NOT NULL CHECK (pg_catalog.isfinite(expires_at)),
    CHECK ((organization_id IS NULL) = (association_id IS NULL))
);

CREATE TABLE c3a2b_private.domain (
    singleton boolean PRIMARY KEY CHECK (singleton),
    audience uuid NOT NULL CHECK (audience <> c3a2b_private.nil_uuid()),
    epoch uuid NOT NULL CHECK (epoch <> c3a2b_private.nil_uuid()),
    key_id uuid NOT NULL CHECK (key_id <> c3a2b_private.nil_uuid()),
    fenced boolean NOT NULL,
    server_port integer NOT NULL CHECK (server_port BETWEEN 1 AND 65535),
    postmaster_started timestamptz NOT NULL CHECK (pg_catalog.isfinite(postmaster_started))
);

CREATE TABLE c3a2b_private.activated_epochs (
    epoch uuid PRIMARY KEY,
    key_id uuid UNIQUE NOT NULL
);

CREATE SEQUENCE c3a2b_private.challenge_nonce AS bigint MINVALUE 1 CACHE 1 NO CYCLE;

-- Keep the challenge after consumption. The row enforces one open per backend/xid while present.
-- The nonce sequence advances outside transaction rollback, even if this row is rolled back.
CREATE TABLE c3a2b_private.challenges (
    backend_pid integer NOT NULL,
    transaction_id xid8 NOT NULL,
    login_role name NOT NULL,
    nonce bigint NOT NULL CHECK (nonce > 0),
    issued_us bigint NOT NULL,
    operation smallint NOT NULL CHECK (operation BETWEEN 1 AND 4),
    kind smallint NOT NULL CHECK (kind IN (2, 3)),
    payload bytea NOT NULL CHECK (pg_catalog.octet_length(payload) BETWEEN 8 AND 2048),
    request_digest bytea NOT NULL CHECK (pg_catalog.octet_length(request_digest) = 32),
    body bytea NOT NULL CHECK (pg_catalog.octet_length(body) = 235),
    PRIMARY KEY (backend_pid, transaction_id)
);

CREATE FUNCTION c3a2b_private.supported_transaction() RETURNS boolean
LANGUAGE sql STABLE SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN pg_catalog.current_setting('transaction_isolation') = 'read committed'
    AND pg_catalog.current_setting('transaction_read_only') = 'off';

CREATE FUNCTION c3a2b_private.is_loopback_primary() RETURNS boolean
LANGUAGE sql STABLE SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN COALESCE(pg_catalog.inet_server_addr() = '127.0.0.1'::inet, false)
    AND NOT pg_catalog.pg_is_in_recovery();

CREATE FUNCTION c3a2b_private.same_instance(p_domain c3a2b_private.domain) RETURNS boolean
LANGUAGE sql STABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN c3a2b_private.is_loopback_primary()
    AND p_domain.server_port = pg_catalog.inet_server_port()
    AND p_domain.postmaster_started = pg_catalog.pg_postmaster_start_time();

CREATE FUNCTION c3a2b_private.epoch_us(p_time timestamptz) RETURNS bigint
LANGUAGE sql IMMUTABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN (EXTRACT(EPOCH FROM p_time) * 1000000)::bigint;

CREATE FUNCTION c3a2b_private.key_is_live(p_key c3a2b_private.keys, p_issued timestamptz, p_observed timestamptz)
RETURNS boolean
LANGUAGE sql IMMUTABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN p_key.status = 'active' AND p_key.not_before <= p_issued AND p_observed < p_key.expires_at;

CREATE FUNCTION c3a2b_private.actor_matches_operation(p_actor c3a2b_private.actor_sessions, p_operation smallint)
RETURNS boolean
LANGUAGE sql IMMUTABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN CASE
    WHEN p_operation IN (1, 2) THEN p_actor.organization_id IS NOT NULL AND p_actor.association_id IS NOT NULL
    WHEN p_operation IN (3, 4) THEN p_actor.organization_id IS NULL AND p_actor.association_id IS NULL
    ELSE false
END;

CREATE FUNCTION c3a2b_private.payload_is_canonical(
    p_payload bytea, p_operation smallint, p_kind smallint, p_terminal_id uuid
) RETURNS boolean
LANGUAGE plpgsql IMMUTABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
AS $payload$
DECLARE
    length_bytes integer := pg_catalog.octet_length(p_payload);
    zero_uuid constant bytea := pg_catalog.uuid_send(c3a2b_private.nil_uuid());
    presence integer;
    next_offset integer := 4;
    uuid_bytes bytea;
    search_bytes integer;
    search_text text;
    time_bytes bytea;
    sort_code integer;
    page_size integer;
BEGIN
    IF length_bytes NOT BETWEEN 8 AND 2048 OR p_operation NOT BETWEEN 1 AND 4 OR p_kind NOT IN (2, 3) THEN
        RETURN false;
    END IF;
    IF pg_catalog.substr(p_payload, 1, 3) <> pg_catalog.decode('000100', 'hex') THEN
        RETURN false;
    END IF;
    presence := pg_catalog.get_byte(p_payload, 3);
    IF presence > 63 OR ((presence & 32) <> 0) <> (p_operation IN (2, 4)) THEN
        RETURN false;
    END IF;

    -- Asset, terminal, location and position UUIDs are present in bit order.
    FOR field_index IN 0..3 LOOP
        IF (presence & (1 << field_index)) <> 0 THEN
            IF next_offset + 16 > length_bytes - 4 THEN
                RETURN false;
            END IF;
            uuid_bytes := pg_catalog.substr(p_payload, next_offset + 1, 16);
            IF uuid_bytes = zero_uuid OR (field_index = 1 AND uuid_bytes <> pg_catalog.uuid_send(p_terminal_id)) THEN
                RETURN false;
            END IF;
            next_offset := next_offset + 16;
        END IF;
    END LOOP;

    IF (presence & 16) <> 0 THEN
        IF next_offset + 2 > length_bytes - 4 THEN
            RETURN false;
        END IF;
        search_bytes := pg_catalog.get_byte(p_payload, next_offset) * 256
            + pg_catalog.get_byte(p_payload, next_offset + 1);
        next_offset := next_offset + 2;
        IF search_bytes > 256 OR next_offset + search_bytes > length_bytes - 4 THEN
            RETURN false;
        END IF;
        BEGIN
            -- convert_from validates UTF-8, including rejecting embedded NUL, even in a UTF-8 database.
            search_text := pg_catalog.convert_from(pg_catalog.substr(p_payload, next_offset + 1, search_bytes), 'UTF8');
        EXCEPTION WHEN character_not_in_repertoire OR untranslatable_character THEN
            RETURN false;
        END;
        IF NOT (search_text IS NFC NORMALIZED) THEN
            RETURN false;
        END IF;
        next_offset := next_offset + search_bytes;
    END IF;

    IF (presence & 32) <> 0 THEN
        IF next_offset + 8 > length_bytes - 4 THEN
            RETURN false;
        END IF;
        time_bytes := pg_catalog.substr(p_payload, next_offset + 1, 8);
        -- Compare network-order two's-complement values within the same sign and the .NET UTC range.
        IF pg_catalog.get_byte(time_bytes, 0) >= 128 THEN
            IF time_bytes < pg_catalog.int8send(-62135596800000000::bigint) THEN
                RETURN false;
            END IF;
        ELSIF time_bytes > pg_catalog.int8send(253402300799999999::bigint) THEN
            RETURN false;
        END IF;
        next_offset := next_offset + 8;
    END IF;

    IF next_offset + 4 <> length_bytes THEN
        RETURN false;
    END IF;
    sort_code := pg_catalog.get_byte(p_payload, next_offset);
    page_size := pg_catalog.get_byte(p_payload, next_offset + 1) * 256
        + pg_catalog.get_byte(p_payload, next_offset + 2);
    IF pg_catalog.get_byte(p_payload, next_offset + 3) <> 1 THEN
        RETURN false;
    END IF;
    IF p_kind = 3 THEN
        RETURN sort_code = 3 AND page_size = 100;
    END IF;
    RETURN sort_code BETWEEN 1 AND 4 AND page_size BETWEEN 1 AND 100;
END;
$payload$;

CREATE FUNCTION c3a2b_private.canonical_body(
    p_domain c3a2b_private.domain, p_actor c3a2b_private.actor_sessions, p_challenge c3a2b_private.challenges
) RETURNS bytea
LANGUAGE sql IMMUTABLE STRICT SECURITY INVOKER
SET search_path TO pg_catalog, pg_temp
RETURN pg_catalog.decode('4d454741413250000001', 'hex')
    || pg_catalog.uuid_send(p_domain.key_id)
    || pg_catalog.uuid_send(p_domain.audience)
    || pg_catalog.uuid_send(p_domain.epoch)
    || pg_catalog.uuid_send(p_actor.executor_id)
    || pg_catalog.int4send(p_challenge.backend_pid)
    || pg_catalog.xid8send(p_challenge.transaction_id)
    || pg_catalog.int8send(p_challenge.nonce)
    || pg_catalog.uuid_send(p_actor.account_id)
    || pg_catalog.uuid_send(p_actor.session_id)
    || pg_catalog.int2send(1::smallint)
    || pg_catalog.int2send(p_challenge.operation)
    || pg_catalog.int4send(1)
    || pg_catalog.decode(CASE WHEN p_challenge.operation IN (2, 4) THEN '000202' ELSE '000101' END, 'hex')
    || pg_catalog.set_byte(pg_catalog.decode('00', 'hex'), 0, p_challenge.kind)
    || pg_catalog.uuid_send(p_actor.terminal_id)
    || pg_catalog.decode(CASE WHEN p_actor.organization_id IS NOT NULL THEN '03' ELSE '00' END, 'hex')
    || pg_catalog.uuid_send(COALESCE(p_actor.organization_id, c3a2b_private.nil_uuid()))
    || pg_catalog.uuid_send(COALESCE(p_actor.association_id, c3a2b_private.nil_uuid()))
    || p_challenge.request_digest
    || pg_catalog.int8send(p_challenge.issued_us)
    || pg_catalog.int8send(p_challenge.issued_us + 5000000);

CREATE FUNCTION c3a2b_api.open_challenge(p_operation smallint, p_kind smallint, p_payload bytea)
RETURNS TABLE (
    key_id uuid, audience uuid, epoch uuid, executor_id uuid, backend_pid integer, transaction_id text,
    nonce bigint, issued_us bigint, account_id uuid, session_id uuid, terminal_id uuid,
    organization_id uuid, association_id uuid
)
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $open$
DECLARE
    gate c3a2b_private.domain%ROWTYPE;
    selected_key c3a2b_private.keys%ROWTYPE;
    actor c3a2b_private.actor_sessions%ROWTYPE;
    challenge c3a2b_private.challenges%ROWTYPE;
    issued_at timestamptz := pg_catalog.transaction_timestamp();
    observed_at timestamptz;
BEGIN
    IF p_operation IS NULL OR p_kind IS NULL OR p_payload IS NULL OR NOT c3a2b_private.supported_transaction() THEN
        RETURN;
    END IF;
    SELECT d.* INTO gate FROM c3a2b_private.domain d WHERE d.singleton;
    IF NOT FOUND OR gate.fenced OR c3a2b_private.same_instance(gate) IS NOT TRUE THEN
        RETURN;
    END IF;
    SELECT k.* INTO selected_key FROM c3a2b_private.keys k
        WHERE (k.key_id, k.audience, k.epoch) = (gate.key_id, gate.audience, gate.epoch);
    IF NOT FOUND THEN
        RETURN;
    END IF;
    SELECT a.* INTO actor FROM c3a2b_private.actor_sessions a WHERE a.login_role = SESSION_USER;
    IF NOT FOUND OR NOT actor.active OR NOT c3a2b_private.actor_matches_operation(actor, p_operation)
        OR NOT c3a2b_private.payload_is_canonical(p_payload, p_operation, p_kind, actor.terminal_id) THEN
        RETURN;
    END IF;
    observed_at := pg_catalog.clock_timestamp();
    IF observed_at < issued_at OR observed_at >= issued_at + interval '5 seconds' OR observed_at >= actor.expires_at
        OR NOT c3a2b_private.key_is_live(selected_key, issued_at, observed_at) THEN
        RETURN;
    END IF;

    challenge.backend_pid := pg_catalog.pg_backend_pid();
    challenge.transaction_id := pg_catalog.pg_current_xact_id();
    IF EXISTS (SELECT 1 FROM c3a2b_private.challenges c
               WHERE (c.backend_pid, c.transaction_id) = (challenge.backend_pid, challenge.transaction_id)) THEN
        RETURN;
    END IF;
    challenge.login_role := SESSION_USER;
    challenge.nonce := pg_catalog.nextval('c3a2b_private.challenge_nonce'::regclass);
    challenge.issued_us := c3a2b_private.epoch_us(issued_at);
    challenge.operation := p_operation;
    challenge.kind := p_kind;
    challenge.payload := p_payload;
    challenge.request_digest := c3a2b_crypto.digest(p_payload, 'sha256');
    challenge.body := c3a2b_private.canonical_body(gate, actor, challenge);
    INSERT INTO c3a2b_private.challenges SELECT (challenge).*;

    RETURN QUERY SELECT gate.key_id, gate.audience, gate.epoch, actor.executor_id,
        challenge.backend_pid, challenge.transaction_id::text, challenge.nonce, challenge.issued_us,
        actor.account_id, actor.session_id, actor.terminal_id, actor.organization_id, actor.association_id;
END;
$open$;

CREATE FUNCTION c3a2b_api.verify_and_consume(p_proof bytea, p_payload bytea) RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $verify$
DECLARE
    hash_algorithm constant text := 'sha256';
    nonce_sequence constant regclass := 'c3a2b_private.challenge_nonce'::regclass;
    rejected_state constant text := 'PZ001';
    rejected_message constant text := 'Scratch proof rejected.';
    gate c3a2b_private.domain%ROWTYPE;
    selected_key c3a2b_private.keys%ROWTYPE;
    actor c3a2b_private.actor_sessions%ROWTYPE;
    challenge c3a2b_private.challenges%ROWTYPE;
    current_xid xid8;
    current_nonce bigint;
    signed_body bytea;
    issued_at timestamptz := pg_catalog.transaction_timestamp();
    observed_at timestamptz;
BEGIN
    IF p_proof IS NULL OR pg_catalog.octet_length(p_proof) <> 267 OR p_payload IS NULL
        OR pg_catalog.octet_length(p_payload) NOT BETWEEN 8 AND 2048
        OR NOT c3a2b_private.supported_transaction()
        OR pg_catalog.substr(p_proof, 1, 10) <> pg_catalog.decode('4d454741413250000001', 'hex') THEN
        RETURN false;
    END IF;
    current_xid := pg_catalog.pg_current_xact_id_if_assigned();
    IF current_xid IS NULL OR pg_catalog.substr(p_proof, 75, 4) <> pg_catalog.int4send(pg_catalog.pg_backend_pid())
        OR pg_catalog.substr(p_proof, 79, 8) <> pg_catalog.xid8send(current_xid) THEN
        RETURN false;
    END IF;
    SELECT c.* INTO challenge FROM c3a2b_private.challenges c
        WHERE (c.backend_pid, c.transaction_id, c.login_role) = (pg_catalog.pg_backend_pid(), current_xid, SESSION_USER);
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    BEGIN
        current_nonce := pg_catalog.currval(nonce_sequence);
    EXCEPTION WHEN object_not_in_prerequisite_state THEN
        -- DISCARD SEQUENCES can remove backend-local state. Without currval, fail closed.
        RETURN false;
    END;
    signed_body := pg_catalog.substr(p_proof, 1, 235);
    IF current_nonce <> challenge.nonce
        OR challenge.issued_us <> c3a2b_private.epoch_us(issued_at)
        OR signed_body <> challenge.body OR p_payload <> challenge.payload
        OR c3a2b_crypto.digest(p_payload, hash_algorithm) <> challenge.request_digest THEN
        RETURN false;
    END IF;

    -- Reject invalid tags without letting the caller retain a fence or key lock.
    SELECT d.* INTO gate FROM c3a2b_private.domain d WHERE d.singleton;
    IF NOT FOUND OR gate.fenced OR c3a2b_private.same_instance(gate) IS NOT TRUE
        OR pg_catalog.substr(p_proof, 11, 16) <> pg_catalog.uuid_send(gate.key_id) THEN
        RETURN false;
    END IF;
    SELECT k.* INTO selected_key FROM c3a2b_private.keys k
        WHERE (k.key_id, k.audience, k.epoch) = (gate.key_id, gate.audience, gate.epoch);
    IF NOT FOUND OR NOT c3a2b_private.key_is_live(selected_key, issued_at, pg_catalog.clock_timestamp()) THEN
        RETURN false;
    END IF;
    IF c3a2b_native.equal_tag(
        c3a2b_crypto.hmac(signed_body, selected_key.key_bytes, hash_algorithm), pg_catalog.substr(p_proof, 236, 32)
    ) IS NOT TRUE THEN
        RETURN false;
    END IF;
    -- Only an authenticated, still-current proof retains the ordered locks until caller transaction end.
    -- On a race that changes the gate, key or actor, roll this block back to release its locks.
    BEGIN
        SELECT d.* INTO gate FROM c3a2b_private.domain d
            WHERE d.singleton AND (d.key_id, d.audience, d.epoch) =
                (selected_key.key_id, selected_key.audience, selected_key.epoch) FOR SHARE OF d;
        IF NOT FOUND OR gate.fenced OR c3a2b_private.same_instance(gate) IS NOT TRUE THEN
            RAISE EXCEPTION USING ERRCODE = rejected_state, MESSAGE = rejected_message;
        END IF;
        SELECT k.* INTO selected_key FROM c3a2b_private.keys k
            WHERE (k.key_id, k.audience, k.epoch) = (gate.key_id, gate.audience, gate.epoch) FOR SHARE OF k;
        IF NOT FOUND OR c3a2b_native.equal_tag(
            c3a2b_crypto.hmac(signed_body, selected_key.key_bytes, hash_algorithm), pg_catalog.substr(p_proof, 236, 32)
        ) IS NOT TRUE THEN
            RAISE EXCEPTION USING ERRCODE = rejected_state, MESSAGE = rejected_message;
        END IF;
        SELECT a.* INTO actor FROM c3a2b_private.actor_sessions a WHERE a.login_role = SESSION_USER FOR SHARE OF a;
        IF NOT FOUND OR NOT actor.active OR NOT c3a2b_private.actor_matches_operation(actor, challenge.operation)
            OR signed_body <> c3a2b_private.canonical_body(gate, actor, challenge)
            OR NOT c3a2b_private.payload_is_canonical(p_payload, challenge.operation, challenge.kind, actor.terminal_id) THEN
            RAISE EXCEPTION USING ERRCODE = rejected_state, MESSAGE = rejected_message;
        END IF;
        observed_at := pg_catalog.clock_timestamp();
        IF observed_at < issued_at OR observed_at >= issued_at + interval '5 seconds' OR observed_at >= actor.expires_at
            OR NOT c3a2b_private.key_is_live(selected_key, issued_at, observed_at) THEN
            RAISE EXCEPTION USING ERRCODE = rejected_state, MESSAGE = rejected_message;
        END IF;
    EXCEPTION WHEN SQLSTATE 'PZ001' THEN
        RETURN false;
    END;

    -- Advancing currval makes this proof permanently stale on this backend even after rollback.
    PERFORM pg_catalog.nextval(nonce_sequence);
    RETURN true;
END;
$verify$;

CREATE FUNCTION c3a2b_api.fence() RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $fence$
BEGIN
    IF SESSION_USER <> 'c3a2b_lifecycle' OR NOT c3a2b_private.supported_transaction()
        OR NOT c3a2b_private.is_loopback_primary() THEN
        RETURN false;
    END IF;
    UPDATE c3a2b_private.domain d SET fenced = true WHERE d.singleton;
    RETURN FOUND;
END;
$fence$;

CREATE FUNCTION c3a2b_api.activate(p_epoch uuid, p_key_id uuid) RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $activate$
DECLARE
    gate c3a2b_private.domain%ROWTYPE;
    selected_key c3a2b_private.keys%ROWTYPE;
    observed_at timestamptz;
BEGIN
    IF SESSION_USER <> 'c3a2b_lifecycle' OR NOT c3a2b_private.supported_transaction()
        OR NOT c3a2b_private.is_loopback_primary()
        OR p_epoch IS NULL OR p_epoch = c3a2b_private.nil_uuid()
        OR p_key_id IS NULL OR p_key_id = c3a2b_private.nil_uuid() THEN
        RETURN false;
    END IF;
    SELECT d.* INTO gate FROM c3a2b_private.domain d WHERE d.singleton FOR UPDATE OF d;
    IF NOT FOUND OR (NOT gate.fenced AND c3a2b_private.same_instance(gate) IS TRUE)
        OR p_epoch = gate.epoch OR p_key_id = gate.key_id
        OR EXISTS (SELECT 1 FROM c3a2b_private.activated_epochs h WHERE h.epoch = p_epoch OR h.key_id = p_key_id) THEN
        RETURN false;
    END IF;
    SELECT k.* INTO selected_key FROM c3a2b_private.keys k
        WHERE (k.key_id, k.audience, k.epoch) = (p_key_id, gate.audience, p_epoch) FOR SHARE OF k;
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    observed_at := pg_catalog.clock_timestamp();
    IF NOT c3a2b_private.key_is_live(selected_key, observed_at, observed_at) THEN
        RETURN false;
    END IF;
    INSERT INTO c3a2b_private.activated_epochs (epoch, key_id) VALUES (gate.epoch, gate.key_id)
        ON CONFLICT (epoch) DO NOTHING;
    INSERT INTO c3a2b_private.activated_epochs (epoch, key_id) VALUES (p_epoch, p_key_id);
    UPDATE c3a2b_private.domain d SET epoch = p_epoch, key_id = p_key_id, fenced = false,
        server_port = pg_catalog.inet_server_port(), postmaster_started = pg_catalog.pg_postmaster_start_time()
        WHERE d.singleton;
    RETURN true;
END;
$activate$;

CREATE FUNCTION c3a2b_api.is_ready() RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $ready$
DECLARE
    gate c3a2b_private.domain%ROWTYPE;
    selected_key c3a2b_private.keys%ROWTYPE;
    observed_at timestamptz;
BEGIN
    IF SESSION_USER <> 'c3a2b_observer' THEN
        RETURN false;
    END IF;
    SELECT d.* INTO gate FROM c3a2b_private.domain d WHERE d.singleton;
    IF NOT FOUND OR gate.fenced OR c3a2b_private.same_instance(gate) IS NOT TRUE THEN
        RETURN false;
    END IF;
    SELECT k.* INTO selected_key FROM c3a2b_private.keys k
        WHERE (k.key_id, k.audience, k.epoch) = (gate.key_id, gate.audience, gate.epoch);
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    observed_at := pg_catalog.clock_timestamp();
    RETURN c3a2b_private.key_is_live(selected_key, observed_at, observed_at);
END;
$ready$;

REVOKE ALL ON ALL TABLES IN SCHEMA c3a2b_private FROM PUBLIC;
REVOKE ALL ON ALL SEQUENCES IN SCHEMA c3a2b_private FROM PUBLIC;
REVOKE ALL ON ALL FUNCTIONS IN SCHEMA c3a2b_private, c3a2b_api FROM PUBLIC;

GRANT USAGE ON SCHEMA c3a2b_api TO c3a2b_executor, c3a2b_history, c3a2b_lifecycle, c3a2b_observer;
GRANT EXECUTE ON FUNCTION c3a2b_api.open_challenge(smallint, smallint, bytea),
    c3a2b_api.verify_and_consume(bytea, bytea) TO c3a2b_executor, c3a2b_history;
GRANT EXECUTE ON FUNCTION c3a2b_api.fence(), c3a2b_api.activate(uuid, uuid) TO c3a2b_lifecycle;
GRANT EXECUTE ON FUNCTION c3a2b_api.is_ready() TO c3a2b_observer;

RESET ROLE;
