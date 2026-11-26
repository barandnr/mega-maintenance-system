namespace MegaMaintenance.IntegrationTests;

internal static class InventoryReadAuditCapabilitySql
{
    internal const string Setup = """
        CREATE SCHEMA c2b_inventory_read_fixture;
        REVOKE ALL ON SCHEMA c2b_inventory_read_fixture FROM PUBLIC;

        CREATE TABLE c2b_inventory_read_fixture.seal(
            singleton boolean PRIMARY KEY CHECK(singleton),
            audience uuid NOT NULL,
            executor name NOT NULL,
            lifetime_ms integer NOT NULL CHECK(lifetime_ms BETWEEN 500 AND 30000),
            inner_pad bytea NOT NULL CHECK(octet_length(inner_pad)=64),
            outer_pad bytea NOT NULL CHECK(octet_length(outer_pad)=64),
            fault text NOT NULL CHECK(fault IN ('none','query','slow-query','omit-parent','duplicate-actor','stale-actor','wrong-actor')),
            stale_actor_event uuid NOT NULL
        );
        CREATE TABLE c2b_inventory_read_fixture.synthetic_scopes(
            id uuid PRIMARY KEY,
            account_id uuid NOT NULL REFERENCES public."AspNetUsers"("Id"),
            terminal_id uuid NOT NULL,
            organization_id uuid NOT NULL,
            association_id uuid NOT NULL,
            revision bigint NOT NULL CHECK(revision>0),
            valid_until_utc timestamptz NOT NULL CHECK(isfinite(valid_until_utc)),
            source_state text NOT NULL CHECK(source_state IN ('complete','cycle','missing','revoked','wrong-origin')),
            UNIQUE(account_id,terminal_id,organization_id,association_id),
            FOREIGN KEY(association_id,organization_id,terminal_id)
                REFERENCES maintenance."OrganizationTerminalAssociations"("Id","OrganizationId","TerminalId")
        );
        CREATE TABLE c2b_inventory_read_fixture.inventory(
            id uuid PRIMARY KEY,
            scope_id uuid NOT NULL REFERENCES c2b_inventory_read_fixture.synthetic_scopes(id)
        );
        REVOKE ALL ON ALL TABLES IN SCHEMA c2b_inventory_read_fixture FROM PUBLIC;

        CREATE FUNCTION c2b_inventory_read_fixture.verify_tag(p_envelope bytea,p_tag bytea) RETURNS boolean
        LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $verify$
        DECLARE expected bytea; difference integer:=0;
        BEGIN
            IF p_envelope IS NULL OR octet_length(p_envelope) NOT BETWEEN 1 AND 768
                OR p_tag IS NULL OR octet_length(p_tag)<>32 THEN RETURN false; END IF;
            SELECT sha256(outer_pad || sha256(inner_pad || p_envelope)) INTO STRICT expected
                FROM c2b_inventory_read_fixture.seal;
            FOR i IN 0..31 LOOP
                difference:=difference | (get_byte(expected,i) # get_byte(p_tag,i));
            END LOOP;
            RETURN difference=0;
        END;
        $verify$;

        CREATE FUNCTION c2b_inventory_read_fixture.epoch_us(p_value timestamptz) RETURNS bigint
        LANGUAGE sql IMMUTABLE STRICT SECURITY INVOKER SET search_path=pg_catalog,pg_temp
        RETURN (extract(epoch FROM p_value)*1000000)::bigint;

        CREATE FUNCTION c2b_inventory_read_fixture.open_challenge()
        RETURNS TABLE(audience uuid,executor text,backend integer,xid text,nonce bigint,deadline_us bigint,observed_us bigint)
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $open$
        DECLARE settings record;
        BEGIN
            SELECT s.audience,s.executor,s.lifetime_ms INTO STRICT settings FROM c2b_inventory_read_fixture.seal s;
            IF session_user<>settings.executor THEN
                RAISE EXCEPTION 'Synthetic inventory lease rejected.' USING ERRCODE='42501';
            END IF;
            RETURN QUERY SELECT settings.audience,settings.executor::text,pg_backend_pid(),pg_current_xact_id()::text,
                nextval('maintenance.inventory_read_attempt_nonce'::regclass),
                c2b_inventory_read_fixture.epoch_us(transaction_timestamp()+settings.lifetime_ms*interval '1 ms'),
                c2b_inventory_read_fixture.epoch_us(clock_timestamp());
        END;
        $open$;

        CREATE FUNCTION c2b_inventory_read_fixture.projected_id(p_id uuid,p_fault text) RETURNS uuid
        LANGUAGE plpgsql VOLATILE STRICT SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $projection$
        BEGIN
            IF p_fault='query' THEN
                RAISE EXCEPTION 'Synthetic projection fault.' USING ERRCODE='23514';
            END IF;
            IF p_fault='slow-query' THEN PERFORM pg_sleep(0.9); END IF;
            RETURN p_id;
        END;
        $projection$;

        CREATE FUNCTION c2b_inventory_read_fixture.execute_read(p_envelope bytea,p_tag bytea)
        RETURNS TABLE(audit_id uuid,result_count bigint,items uuid[],deadline_us bigint)
        LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $execute$
        DECLARE
            settings record; fields text[]; current_nonce bigint; signed_nonce bigint; lease_deadline bigint;
            account_id uuid; session_id uuid; requested_terminal uuid; requested_organization uuid; requested_association uuid;
            read_kind smallint; authority record; actor maintenance."AuditEvents"%ROWTYPE;
            observed timestamptz; read_correlation uuid; digest bytea;
        BEGIN
            SELECT s.audience,s.executor,s.lifetime_ms,s.fault,s.stale_actor_event INTO STRICT settings
                FROM c2b_inventory_read_fixture.seal s;
            IF session_user<>settings.executor OR NOT c2b_inventory_read_fixture.verify_tag(p_envelope,p_tag) THEN
                RAISE EXCEPTION 'Synthetic inventory envelope rejected.' USING ERRCODE='42501';
            END IF;
            BEGIN
                fields:=string_to_array(convert_from(p_envelope,'UTF8'),'|');
                IF cardinality(fields) IS DISTINCT FROM 16 OR fields[1]<>'1' OR fields[2]<>settings.audience::text
                    OR fields[3]<>settings.executor::text OR fields[4]<>pg_backend_pid()::text
                    OR fields[5]<>pg_current_xact_id()::text OR fields[6]!~'^[1-9][0-9]{0,18}$'
                    OR fields[7]!~'^[1-9][0-9]{0,18}$' OR fields[10]<>'1' OR fields[11]<>'1'
                    OR fields[12]<>'1' OR fields[13] NOT IN ('2','3') THEN
                    RAISE EXCEPTION 'Synthetic inventory envelope rejected.' USING ERRCODE='42501';
                END IF;
                signed_nonce:=fields[6]::bigint;
                lease_deadline:=fields[7]::bigint;
                account_id:=fields[8]::uuid;
                session_id:=fields[9]::uuid;
                read_kind:=fields[13]::smallint;
                requested_terminal:=fields[14]::uuid;
                requested_organization:=fields[15]::uuid;
                requested_association:=fields[16]::uuid;
                IF account_id::text<>fields[8] OR session_id::text<>fields[9] OR requested_terminal::text<>fields[14]
                    OR requested_organization::text<>fields[15] OR requested_association::text<>fields[16] THEN
                    RAISE EXCEPTION 'Synthetic inventory envelope rejected.' USING ERRCODE='42501';
                END IF;
                current_nonce:=currval('maintenance.inventory_read_attempt_nonce'::regclass);
            EXCEPTION WHEN data_exception OR object_not_in_prerequisite_state THEN
                RAISE EXCEPTION 'Synthetic inventory envelope rejected.' USING ERRCODE='42501';
            END;
            IF current_nonce<>signed_nonce OR lease_deadline<=c2b_inventory_read_fixture.epoch_us(clock_timestamp())
                OR lease_deadline<>c2b_inventory_read_fixture.epoch_us(transaction_timestamp()+settings.lifetime_ms*interval '1 ms') THEN
                RAISE EXCEPTION 'Synthetic inventory envelope rejected.' USING ERRCODE='42501';
            END IF;

            -- Backend-local currval advances even when the statement or the containing savepoint rolls back.
            PERFORM nextval('maintenance.inventory_read_attempt_nonce'::regclass);
            PERFORM maintenance.record_audit_begin_actor(account_id,session_id);
            actor:=maintenance.record_audit_assert_actor();

            SELECT s.id,s.terminal_id,s.organization_id,s.association_id,s.revision,s.valid_until_utc
                INTO authority FROM c2b_inventory_read_fixture.synthetic_scopes s
                WHERE (s.account_id,s.terminal_id,s.organization_id,s.association_id)
                    =(actor."ActorAccountId",requested_terminal,requested_organization,requested_association)
                    AND s.source_state='complete' AND s.valid_until_utc>clock_timestamp();
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Synthetic inventory scope unavailable.' USING ERRCODE='42501';
            END IF;

            -- Projection and receipt derive from one bounded, materialized result set.
            WITH visible AS MATERIALIZED (
                SELECT c2b_inventory_read_fixture.projected_id(i.id,settings.fault) AS id
                FROM c2b_inventory_read_fixture.inventory i WHERE i.scope_id=authority.id
                ORDER BY i.id LIMIT 9
            )
            SELECT count(*),CASE WHEN read_kind=2 THEN coalesce(array_agg(v.id ORDER BY v.id),'{}'::uuid[])
                ELSE '{}'::uuid[] END INTO result_count,items FROM visible v;
            IF result_count>8 THEN
                RAISE EXCEPTION 'Synthetic inventory projection bound exceeded.' USING ERRCODE='54000';
            END IF;

            actor:=maintenance.record_audit_assert_actor();
            observed:=clock_timestamp();
            deadline_us:=least(lease_deadline,c2b_inventory_read_fixture.epoch_us(authority.valid_until_utc),
                c2b_inventory_read_fixture.epoch_us(actor."ActorValidUntilUtc"));
            IF deadline_us<=c2b_inventory_read_fixture.epoch_us(observed) THEN
                RAISE EXCEPTION 'Synthetic inventory deadline elapsed.' USING ERRCODE='42501';
            END IF;

            audit_id:=gen_random_uuid();
            read_correlation:=gen_random_uuid();
            digest:=sha256(convert_to(concat_ws('|',1,actor."ActorAccountId",authority.id,authority.terminal_id,
                authority.organization_id,authority.association_id,authority.revision,1,1,1,read_kind),'UTF8'));
            FOR write_number IN 1..CASE WHEN settings.fault='duplicate-actor' THEN 2 ELSE 1 END LOOP
                INSERT INTO maintenance."InventoryReadAuditDetails"(
                    "AuditEventId","ActorValidationEventId","ActorAccountId","DatabaseTransactionId","CorrelationId",
                    "OperationCode","PolicyVersion","ProjectionCode","AccessMode","ReadKind","ScopeTerminalId",
                    "ScopeOrganizationId","ScopeAssociationId","AsOfUtc","TargetKind","TargetResourceId",
                    "ResultCount","ObservedAtUtc","BindingDigest")
                VALUES(audit_id,CASE WHEN settings.fault='stale-actor' THEN settings.stale_actor_event ELSE actor."Id" END,
                    CASE WHEN settings.fault='wrong-actor' THEN gen_random_uuid() ELSE actor."ActorAccountId" END,
                    pg_current_xact_id(),read_correlation,
                    1,1,1,1,read_kind,authority.terminal_id,authority.organization_id,authority.association_id,
                    NULL,0,NULL,result_count,observed,digest);
                IF settings.fault<>'omit-parent' THEN PERFORM maintenance.append_inventory_read(audit_id); END IF;
                IF settings.fault='duplicate-actor' THEN
                    audit_id:=gen_random_uuid();
                    read_correlation:=gen_random_uuid();
                END IF;
            END LOOP;
            RETURN NEXT;
        END;
        $execute$;

        REVOKE ALL ON ALL FUNCTIONS IN SCHEMA c2b_inventory_read_fixture FROM PUBLIC;
        ALTER FUNCTION c2b_inventory_read_fixture.open_challenge() OWNER TO mega_inventory_read_facade_owner;
        ALTER FUNCTION c2b_inventory_read_fixture.execute_read(bytea,bytea) OWNER TO mega_inventory_read_facade_owner;
        GRANT USAGE ON SCHEMA c2b_inventory_read_fixture TO mega_inventory_read_facade_owner;
        GRANT EXECUTE ON FUNCTION c2b_inventory_read_fixture.verify_tag(bytea,bytea),
            c2b_inventory_read_fixture.epoch_us(timestamptz),c2b_inventory_read_fixture.projected_id(uuid,text)
            TO mega_inventory_read_facade_owner;
        GRANT SELECT(audience,executor,lifetime_ms,fault,stale_actor_event) ON c2b_inventory_read_fixture.seal
            TO mega_inventory_read_facade_owner;
        GRANT SELECT ON c2b_inventory_read_fixture.synthetic_scopes,c2b_inventory_read_fixture.inventory
            TO mega_inventory_read_facade_owner;
        """;

    internal const string OmitReceipt = """
        CREATE FUNCTION c2b_inventory_read_fixture.omit_receipt() RETURNS trigger
        LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$
        BEGIN RETURN NULL; END;
        $fault$;
        REVOKE ALL ON FUNCTION c2b_inventory_read_fixture.omit_receipt() FROM PUBLIC;
        CREATE TRIGGER zz_c2b_omit_receipt BEFORE INSERT ON maintenance."InventoryReadAuditDetails"
            FOR EACH ROW EXECUTE FUNCTION c2b_inventory_read_fixture.omit_receipt();
        """;

    internal const string RewriteParent = """
        CREATE FUNCTION c2b_inventory_read_fixture.rewrite_parent() RETURNS trigger
        LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$
        BEGIN NEW."CorrelationId":=gen_random_uuid(); RETURN NEW; END;
        $fault$;
        REVOKE ALL ON FUNCTION c2b_inventory_read_fixture.rewrite_parent() FROM PUBLIC;
        CREATE TRIGGER zz_c2b_rewrite_parent BEFORE INSERT ON maintenance."AuditEvents"
            FOR EACH ROW WHEN (NEW."EventKind"=17) EXECUTE FUNCTION c2b_inventory_read_fixture.rewrite_parent();
        """;

    internal const string HoldCommit = """
        CREATE FUNCTION c2b_inventory_read_fixture.hold_commit() RETURNS trigger
        LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$
        BEGIN PERFORM pg_advisory_xact_lock(882964065); RETURN NULL; END;
        $fault$;
        REVOKE ALL ON FUNCTION c2b_inventory_read_fixture.hold_commit() FROM PUBLIC;
        CREATE CONSTRAINT TRIGGER zz_c2b_hold_commit AFTER INSERT ON maintenance."AuditEvents"
            DEFERRABLE INITIALLY DEFERRED FOR EACH ROW WHEN (NEW."EventKind"=17)
            EXECUTE FUNCTION c2b_inventory_read_fixture.hold_commit();
        """;
}
