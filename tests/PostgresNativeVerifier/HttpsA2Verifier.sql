-- Bootstrap installs this optional fixture after the native verifier cases and Identity migrations.
SET LOCAL search_path TO pg_catalog, pg_temp;

CREATE SCHEMA c3a3b_api AUTHORIZATION c3a2b_owner;
REVOKE ALL ON SCHEMA c3a3b_api FROM PUBLIC;

GRANT USAGE ON SCHEMA public TO c3a2b_owner, c3a2b_general;
GRANT SELECT ("Id", "IsActive", "TwoFactorEnabled", "SecurityStamp")
    ON public."AspNetUsers" TO c3a2b_owner;
GRANT SELECT ("Id", "UserId", "RevokedAtUtc", "IdleExpiresAtUtc", "AbsoluteExpiresAtUtc", "SecurityStampAtIssue")
    ON public."UserSessions" TO c3a2b_owner;

-- The separate HTTPS app login has the same Identity access as the integration app runtime.
GRANT SELECT, INSERT, UPDATE ON public."AspNetUsers", public."UserSessions" TO c3a2b_general;
GRANT SELECT ON public."AspNetRoles", public."AspNetUserRoles", public."AspNetUserClaims" TO c3a2b_general;

SET LOCAL ROLE c3a2b_owner;

CREATE FUNCTION c3a3b_api.verify_a2_and_consume(p_proof bytea, p_payload bytea) RETURNS boolean
LANGUAGE plpgsql VOLATILE SECURITY DEFINER
SET search_path TO pg_catalog, pg_temp
AS $verify_a2$
DECLARE
    signed_account_id uuid;
    signed_session_id uuid;
    idle_expires_at timestamptz;
    absolute_expires_at timestamptz;
    observed_at timestamptz;
BEGIN
    IF SESSION_USER <> 'c3a2b_executor' THEN
        RETURN false;
    END IF;
    IF c3a2b_api.verify_and_consume(p_proof, p_payload) IS NOT TRUE THEN
        RETURN false;
    END IF;

    -- These are the 1-based offsets of the UUIDs in the authenticated proof body.
    signed_account_id := pg_catalog.encode(pg_catalog.substr(p_proof, 95, 16), 'hex')::uuid;
    signed_session_id := pg_catalog.encode(pg_catalog.substr(p_proof, 111, 16), 'hex')::uuid;

    -- The volatile query takes a fresh READ COMMITTED snapshot within the native verifier transaction.
    SELECT s."IdleExpiresAtUtc", s."AbsoluteExpiresAtUtc"
        INTO idle_expires_at, absolute_expires_at
        FROM public."AspNetUsers" u
        JOIN public."UserSessions" s ON s."UserId" = u."Id" AND s."Id" = signed_session_id
        WHERE u."Id" = signed_account_id
            AND u."IsActive"
            AND NOT u."TwoFactorEnabled"
            AND u."SecurityStamp" COLLATE pg_catalog."C" <> ''
            AND s."SecurityStampAtIssue" COLLATE pg_catalog."C" = u."SecurityStamp"
            AND s."RevokedAtUtc" IS NULL;
    IF NOT FOUND THEN
        RETURN false;
    END IF;

    observed_at := pg_catalog.clock_timestamp();
    RETURN observed_at < idle_expires_at AND observed_at < absolute_expires_at;
END;
$verify_a2$;

REVOKE EXECUTE ON FUNCTION c3a2b_api.verify_and_consume(bytea, bytea) FROM c3a2b_executor, c3a2b_history;
REVOKE EXECUTE ON FUNCTION c3a3b_api.verify_a2_and_consume(bytea, bytea) FROM PUBLIC;
GRANT USAGE ON SCHEMA c3a3b_api TO c3a2b_executor;
GRANT EXECUTE ON FUNCTION c3a3b_api.verify_a2_and_consume(bytea, bytea) TO c3a2b_executor;

RESET ROLE;
