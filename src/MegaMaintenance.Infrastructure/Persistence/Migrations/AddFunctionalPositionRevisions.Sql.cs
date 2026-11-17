namespace MegaMaintenance.Infrastructure.Persistence.Migrations;

public partial class AddFunctionalPositionRevisions
{
    private static readonly string[] PositionColumns = ["TerminalId", "Id"];
    private static readonly string[] RevisionColumns = ["TerminalId", "PositionId", "RevisionNumber"];
    private static readonly string[] PreviousColumns = ["TerminalId", "PositionId", "PreviousRevisionNumber"];
    private const string IntegrityAndPrivileges = """
        CREATE FUNCTION maintenance.functional_positions_reject_mutation() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $guard$
        BEGIN
            RAISE EXCEPTION 'Position identities and revisions cannot be updated, deleted or truncated.' USING ERRCODE='42501';
        END;
        $guard$;

        CREATE FUNCTION maintenance.functional_position_revision_insert() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $append$
        DECLARE latest bigint;
        BEGIN
            IF TG_RELID <> 'maintenance."FunctionalPositionRevisions"'::regclass OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' THEN
                RAISE EXCEPTION 'Invalid position revision trigger context.' USING ERRCODE='42501';
            END IF;
            -- Serialize a position's proposals without mutating its immutable header.
            PERFORM 1 FROM maintenance."FunctionalPositions"
                WHERE "Id"=NEW."PositionId" AND "TerminalId"=NEW."TerminalId" FOR UPDATE;
            IF FOUND AND NEW."RevisionNumber" IS NOT NULL THEN
                SELECT max("RevisionNumber") INTO latest FROM maintenance."FunctionalPositionRevisions"
                    WHERE "PositionId"=NEW."PositionId" AND "TerminalId"=NEW."TerminalId";
                IF latest IS NULL THEN
                    IF NEW."RevisionNumber" IS DISTINCT FROM 1::bigint OR NEW."PreviousRevisionNumber" IS NOT NULL THEN
                        RAISE EXCEPTION 'The first position revision must be 1 with no predecessor.'
                            USING ERRCODE='23514', CONSTRAINT='CK_PositionRevisions_Sequence';
                    END IF;
                ELSIF latest=9223372036854775807 THEN
                    RAISE EXCEPTION 'Position revision sequence exhausted.' USING ERRCODE='23514', CONSTRAINT='CK_PositionRevisions_Sequence';
                ELSIF NEW."RevisionNumber" IS DISTINCT FROM latest+1 OR NEW."PreviousRevisionNumber" IS DISTINCT FROM latest THEN
                    RAISE EXCEPTION 'Stale or nonconsecutive position revision; reread the committed predecessor.'
                        USING ERRCODE='23514', CONSTRAINT='CK_PositionRevisions_Sequence';
                END IF;
            END IF;
            -- Real FK/NOT NULL constraints reject missing headers and null identities.
            -- Never accept a caller's forged recording time as a physical event or commit timestamp.
            NEW."RecordedAtUtc" := pg_catalog.clock_timestamp();
            RETURN NEW;
        END;
        $append$;

        CREATE FUNCTION maintenance.functional_position_require_initial_revision() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path = pg_catalog, pg_temp AS $initial$
        BEGIN
            IF TG_RELID <> 'maintenance."FunctionalPositions"'::regclass OR TG_OP <> 'INSERT' OR TG_LEVEL <> 'ROW' THEN
                RAISE EXCEPTION 'Invalid initial revision trigger context.' USING ERRCODE='42501';
            END IF;
            IF NOT EXISTS (SELECT 1 FROM maintenance."FunctionalPositionRevisions"
                WHERE "TerminalId"=NEW."TerminalId" AND "PositionId"=NEW."Id" AND "RevisionNumber"=1) THEN
                RAISE EXCEPTION 'A position cannot commit without its initial revision.'
                    USING ERRCODE='23514', CONSTRAINT='CK_FunctionalPositions_InitialRevision';
            END IF;
            RETURN NULL;
        END;
        $initial$;

        REVOKE ALL ON FUNCTION maintenance.functional_positions_reject_mutation() FROM PUBLIC;
        REVOKE ALL ON FUNCTION maintenance.functional_position_revision_insert() FROM PUBLIC;
        REVOKE ALL ON FUNCTION maintenance.functional_position_require_initial_revision() FROM PUBLIC;

        CREATE TRIGGER functional_positions_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
        ON maintenance."FunctionalPositions" FOR EACH STATEMENT
        EXECUTE FUNCTION maintenance.functional_positions_reject_mutation();
        CREATE TRIGGER functional_position_revisions_immutable BEFORE UPDATE OR DELETE OR TRUNCATE
        ON maintenance."FunctionalPositionRevisions" FOR EACH STATEMENT
        EXECUTE FUNCTION maintenance.functional_positions_reject_mutation();
        CREATE TRIGGER functional_position_revisions_insert BEFORE INSERT
        ON maintenance."FunctionalPositionRevisions" FOR EACH ROW
        EXECUTE FUNCTION maintenance.functional_position_revision_insert();
        CREATE CONSTRAINT TRIGGER functional_positions_require_initial_revision
        AFTER INSERT ON maintenance."FunctionalPositions" DEFERRABLE INITIALLY DEFERRED
        FOR EACH ROW EXECUTE FUNCTION maintenance.functional_position_require_initial_revision();

        DO $acl$
        BEGIN
            IF EXISTS (
                SELECT 1 FROM pg_class c
                CROSS JOIN LATERAL aclexplode(COALESCE(c.relacl,acldefault('r',c.relowner))) a
                WHERE c.oid IN ('maintenance."FunctionalPositions"'::regclass,'maintenance."FunctionalPositionRevisions"'::regclass)
                    AND a.grantee<>c.relowner
            ) OR EXISTS (
                SELECT 1 FROM pg_proc p
                CROSS JOIN LATERAL aclexplode(COALESCE(p.proacl,acldefault('f',p.proowner))) a
                WHERE p.oid IN ('maintenance.functional_positions_reject_mutation()'::regprocedure,
                    'maintenance.functional_position_revision_insert()'::regprocedure,
                    'maintenance.functional_position_require_initial_revision()'::regprocedure)
                    AND a.grantee<>p.proowner
            ) THEN
                RAISE EXCEPTION 'Unexpected functional position privileges; operator review required.' USING ERRCODE='42501';
            END IF;
        END;
        $acl$;
        """;
}
