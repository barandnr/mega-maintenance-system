namespace MegaMaintenance.IntegrationTests;

internal static class ProtectedInventoryReadAuditSpikeSql
{
    // SPIKE ONLY: this companion journal uses a distinct event vocabulary. Real AuditEvents and its existing guards are untouched.
    internal const string Setup = """
        DO $roles$
        BEGIN
            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='mega_c1d_spike_read_owner') THEN
                CREATE ROLE mega_c1d_spike_read_owner NOLOGIN NOSUPERUSER NOINHERIT NOBYPASSRLS NOCREATEROLE NOCREATEDB NOREPLICATION;
            END IF;
            IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname='mega_c1d_spike_read_executor') THEN
                CREATE ROLE mega_c1d_spike_read_executor NOLOGIN NOSUPERUSER NOINHERIT NOBYPASSRLS NOCREATEROLE NOCREATEDB NOREPLICATION;
            END IF;
            IF EXISTS (SELECT 1 FROM pg_roles r
                WHERE r.rolname IN ('mega_c1d_spike_read_owner','mega_c1d_spike_read_executor')
                AND (r.rolcanlogin OR r.rolsuper OR r.rolinherit OR r.rolbypassrls
                    OR r.rolcreaterole OR r.rolcreatedb OR r.rolreplication OR EXISTS (
                        SELECT 1 FROM pg_auth_members m WHERE m.roleid=r.oid OR m.member=r.oid))) THEN
                RAISE EXCEPTION 'Unexpected privilege on C1-C.1d read audit spike role.' USING ERRCODE='42501';
            END IF;
        END;
        $roles$;

        CREATE SCHEMA c1d_read_audit_spike;
        REVOKE ALL ON SCHEMA c1d_read_audit_spike FROM PUBLIC;
        CREATE TABLE c1d_read_audit_spike.read_scopes(
            id uuid PRIMARY KEY,
            account_id uuid NOT NULL REFERENCES public."AspNetUsers"("Id"),
            organization_id uuid NOT NULL,
            terminal_id uuid NOT NULL,
            association_id uuid NOT NULL,
            UNIQUE(account_id,organization_id,terminal_id),
            UNIQUE(id,account_id,organization_id,terminal_id,association_id),
            FOREIGN KEY(association_id,organization_id,terminal_id)
                REFERENCES maintenance."OrganizationTerminalAssociations"("Id","OrganizationId","TerminalId")
        );
        CREATE TABLE c1d_read_audit_spike.commit_eligibility(
            scope_id uuid PRIMARY KEY REFERENCES c1d_read_audit_spike.read_scopes(id)
        );
        CREATE TABLE c1d_read_audit_spike.read_journal(
            database_transaction_id xid8 PRIMARY KEY,
            event_name text NOT NULL CHECK(event_name='SpikeInventoryProjectionRead'),
            operation_key text NOT NULL CHECK(operation_key='spike.inventory.active-asset-ids'),
            projection text NOT NULL CHECK(projection='active-asset-ids'),
            actor_event_id uuid NOT NULL UNIQUE REFERENCES maintenance."AuditEvents"("Id"),
            actor_account_id uuid NOT NULL,
            correlation_id uuid NOT NULL UNIQUE,
            target_terminal_id uuid NOT NULL,
            scope_organization_id uuid NOT NULL,
            scope_association_id uuid NOT NULL,
            fixture_scope_id uuid NOT NULL,
            recorded_at_utc timestamptz NOT NULL CHECK(isfinite(recorded_at_utc)),
            outcome smallint NOT NULL CHECK(outcome=2),
            result_count integer NOT NULL CHECK(result_count BETWEEN 0 AND 2),
            FOREIGN KEY(fixture_scope_id,actor_account_id,scope_organization_id,target_terminal_id,scope_association_id)
                REFERENCES c1d_read_audit_spike.read_scopes(id,account_id,organization_id,terminal_id,association_id),
            CONSTRAINT spike_commit_eligibility_fk FOREIGN KEY(fixture_scope_id)
                REFERENCES c1d_read_audit_spike.commit_eligibility(scope_id) DEFERRABLE INITIALLY DEFERRED
        );
        REVOKE ALL ON ALL TABLES IN SCHEMA c1d_read_audit_spike FROM PUBLIC;

        CREATE FUNCTION c1d_read_audit_spike.read_active_asset_ids(p_organization uuid,p_terminal uuid) RETURNS uuid[]
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $read$
        DECLARE
            provenance maintenance."AuditEvents"%ROWTYPE;
            authorized_read record;
        BEGIN
            provenance:=maintenance.record_audit_assert_actor();

            -- read_scopes is a synthetic administrative allow-list. This snapshot does not test real policy or revocation locking.
            SELECT s.id AS scope_id,a."Id" AS association_id,a."OrganizationId" AS organization_id,a."TerminalId" AS terminal_id,
                ARRAY(
                    SELECT i."AssetId" FROM maintenance."AssetInstallations" i
                    WHERE i."TerminalId"=a."TerminalId" AND i."ClosedRecordedAtUtc" IS NULL
                    ORDER BY i."AssetId" LIMIT 3
                ) AS assets
            INTO authorized_read
            FROM c1d_read_audit_spike.read_scopes s
            JOIN maintenance."AccountOrganizationMemberships" m
                ON (m."AccountId",m."OrganizationId")=(s.account_id,s.organization_id)
            JOIN maintenance."OrganizationTerminalAssociations" a
                ON (a."Id",a."OrganizationId",a."TerminalId")=(s.association_id,s.organization_id,s.terminal_id)
            WHERE s.account_id=provenance."ActorAccountId" AND s.organization_id=p_organization AND s.terminal_id=p_terminal
                AND m."RevokedAtUtc" IS NULL AND a."ValidFromUtc"<=statement_timestamp()
                AND (a."ValidUntilUtc" IS NULL OR a."ValidUntilUtc">statement_timestamp());
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Synthetic inventory-read scope is unavailable.' USING ERRCODE='42501';
            END IF;
            IF cardinality(authorized_read.assets)>2 THEN
                RAISE EXCEPTION 'Synthetic inventory-read projection exceeds its fixed limit.' USING ERRCODE='54000';
            END IF;

            INSERT INTO c1d_read_audit_spike.read_journal(
                database_transaction_id,event_name,operation_key,projection,actor_event_id,actor_account_id,correlation_id,
                target_terminal_id,scope_organization_id,scope_association_id,fixture_scope_id,recorded_at_utc,outcome,result_count)
            VALUES(pg_current_xact_id(),'SpikeInventoryProjectionRead','spike.inventory.active-asset-ids','active-asset-ids',
                provenance."Id",provenance."ActorAccountId",provenance."CorrelationId",
                authorized_read.terminal_id,authorized_read.organization_id,authorized_read.association_id,authorized_read.scope_id,
                clock_timestamp(),2,cardinality(authorized_read.assets));
            RETURN authorized_read.assets;
        END;
        $read$;

        ALTER FUNCTION c1d_read_audit_spike.read_active_asset_ids(uuid,uuid) OWNER TO mega_c1d_spike_read_owner;
        REVOKE ALL ON FUNCTION c1d_read_audit_spike.read_active_asset_ids(uuid,uuid) FROM PUBLIC;
        GRANT USAGE ON SCHEMA maintenance,c1d_read_audit_spike TO mega_c1d_spike_read_owner,mega_c1d_spike_read_executor;
        GRANT EXECUTE ON FUNCTION maintenance.record_audit_assert_actor() TO mega_c1d_spike_read_owner;
        GRANT EXECUTE ON FUNCTION maintenance.record_audit_begin_actor(uuid,uuid),
            c1d_read_audit_spike.read_active_asset_ids(uuid,uuid) TO mega_c1d_spike_read_executor;
        GRANT SELECT ON c1d_read_audit_spike.read_scopes TO mega_c1d_spike_read_owner;
        GRANT INSERT ON c1d_read_audit_spike.read_journal TO mega_c1d_spike_read_owner;
        GRANT SELECT("AccountId","OrganizationId","RevokedAtUtc")
            ON maintenance."AccountOrganizationMemberships" TO mega_c1d_spike_read_owner;
        GRANT SELECT("Id","OrganizationId","TerminalId","ValidFromUtc","ValidUntilUtc")
            ON maintenance."OrganizationTerminalAssociations" TO mega_c1d_spike_read_owner;
        GRANT SELECT("AssetId","TerminalId","ClosedRecordedAtUtc")
            ON maintenance."AssetInstallations" TO mega_c1d_spike_read_owner;
        """;
}
