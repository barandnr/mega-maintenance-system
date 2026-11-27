-- Install only in the attested cold clone after the native and HTTPS rollback probes.
SET LOCAL search_path TO pg_catalog, pg_temp;
CREATE SCHEMA c3a3c_api AUTHORIZATION c3a2b_owner;
REVOKE ALL ON SCHEMA c3a3c_api FROM PUBLIC;

SET LOCAL ROLE c3a2b_owner;

-- These stand-ins carry no application audit or inventory data.
CREATE TABLE c3a3c_api.parent (
    correlation uuid PRIMARY KEY,
    xid xid8 NOT NULL,
    pid integer NOT NULL,
    audience uuid NOT NULL,
    epoch uuid NOT NULL,
    kind smallint NOT NULL CHECK (kind = 17),
    result_bytes integer NOT NULL CHECK (result_bytes BETWEEN 1 AND 65536),
    UNIQUE (correlation, xid, kind)
);

CREATE TABLE c3a3c_api.receipt (
    correlation uuid PRIMARY KEY,
    xid xid8 NOT NULL,
    kind smallint NOT NULL,
    FOREIGN KEY (correlation, xid, kind) REFERENCES c3a3c_api.parent (correlation, xid, kind)
);

ALTER TABLE c3a3c_api.parent ADD FOREIGN KEY (correlation)
    REFERENCES c3a3c_api.receipt (correlation) DEFERRABLE INITIALLY DEFERRED;

CREATE FUNCTION c3a3c_api.stage_result(
    p_wire bytea, p_payload bytea, p_correlation uuid, p_result_bytes integer, p_omit_receipt boolean
) RETURNS boolean
LANGUAGE plpgsql VOLATILE STRICT SECURITY DEFINER SET search_path TO pg_catalog, pg_temp
AS $stage$
DECLARE
    active_domain c3a2b_private.domain%ROWTYPE;
    current_xid xid8;
BEGIN
    IF SESSION_USER <> 'c3a2b_executor' OR p_result_bytes NOT BETWEEN 1 AND 65536
        OR pg_catalog.current_setting('fsync') <> 'on'
        OR pg_catalog.current_setting('synchronous_commit') <> 'on'
        OR c3a3b_api.verify_a2_and_consume(p_wire, p_payload) IS DISTINCT FROM true THEN
        RETURN false;
    END IF;

    SELECT d.* INTO STRICT active_domain FROM c3a2b_private.domain AS d WHERE d.singleton;
    current_xid := pg_catalog.pg_current_xact_id();
    INSERT INTO c3a3c_api.parent (correlation, xid, pid, audience, epoch, kind, result_bytes)
    VALUES (p_correlation, current_xid, pg_catalog.pg_backend_pid(), active_domain.audience, active_domain.epoch, 17, p_result_bytes);
    IF NOT p_omit_receipt THEN
        INSERT INTO c3a3c_api.receipt (correlation, xid, kind) VALUES (p_correlation, current_xid, 17);
    END IF;
    RETURN true;
END;
$stage$;

CREATE FUNCTION c3a3c_api.confirm_result(
    p_correlation uuid, p_xid text, p_pid integer, p_audience uuid, p_epoch uuid, p_result_bytes integer
) RETURNS boolean
LANGUAGE sql STABLE STRICT SECURITY DEFINER SET search_path TO pg_catalog, pg_temp
RETURN SESSION_USER = 'c3a2b_observer'
    AND pg_catalog.current_setting('transaction_read_only') = 'on'
    AND pg_catalog.current_setting('fsync') = 'on'
    AND COALESCE(pg_catalog.pg_xact_status(p_xid::xid8) = 'committed', false)
    AND EXISTS (
        SELECT 1
          FROM c3a3c_api.parent AS p
          JOIN c3a3c_api.receipt AS r USING (correlation, xid, kind)
          JOIN c3a2b_private.domain AS d ON d.singleton AND d.audience = p.audience AND d.epoch = p.epoch
         WHERE p.correlation = p_correlation AND p.xid = p_xid::xid8 AND p.pid = p_pid
           AND p.audience = p_audience AND p.epoch = p_epoch AND p.kind = 17 AND p.result_bytes = p_result_bytes
           AND NOT d.fenced AND c3a2b_private.same_instance(d)
    );

GRANT USAGE ON SCHEMA c3a3c_api TO c3a2b_executor, c3a2b_observer;
GRANT EXECUTE ON FUNCTION c3a3c_api.stage_result(bytea, bytea, uuid, integer, boolean) TO c3a2b_executor;
GRANT EXECUTE ON FUNCTION c3a3c_api.confirm_result(uuid, text, integer, uuid, uuid, integer) TO c3a2b_observer;
