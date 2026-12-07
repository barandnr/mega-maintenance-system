using System.Globalization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed record EquipmentCommandIdentity(Guid AccountId, string KeyDigest, OperationKey Operation,
    Guid TerminalId, Guid LocationId, int PayloadVersion, string PayloadDigest);

internal sealed record CommittedEquipmentCommand(Guid CommandId, EquipmentCommandIdentity Identity,
    EquipmentCommitEvidence Evidence, Guid ActorAuditId);

internal static class EquipmentRegistrationCommandLedger
{
    private const string ResultColumns = """
        command_id, account_id, key_digest, operation, terminal_id, location_id, payload_version, payload_digest,
        original_session_id, asset_id, installation_id, correlation_id, transaction_id::text, writer_pid,
        opened_tree_version, opened_recorded_at_utc, actor_valid_until_utc, actor_audit_id
        """;

    internal static async Task InstallAsync(CreateAndInstallPhysicalAssetTestSupport pilot)
    {
        // The existing pilot setup has verified the connection and the fresh disposable database.
        await using var admin = await pilot.OpenObserverAsync();
        await HistoryTestSupport.ExecuteAsync(admin, """
            CREATE SCHEMA step5d_idempotency;
            REVOKE ALL ON SCHEMA step5d_idempotency FROM PUBLIC;
            CREATE TABLE step5d_idempotency.command_ledger (
                command_id uuid PRIMARY KEY DEFAULT pg_catalog.gen_random_uuid(),
                account_id uuid NOT NULL,
                key_digest text COLLATE "C" NOT NULL CHECK (key_digest ~ '^[0-9A-F]{64}$'),
                operation text COLLATE "C" NOT NULL,
                terminal_id uuid NOT NULL,
                location_id uuid NOT NULL,
                payload_version integer NOT NULL CHECK (payload_version > 0),
                payload_digest text COLLATE "C" NOT NULL CHECK (payload_digest ~ '^[0-9A-F]{64}$'),
                original_session_id uuid NOT NULL,
                transaction_id xid8 NOT NULL UNIQUE DEFAULT pg_catalog.pg_current_xact_id(),
                writer_pid integer NOT NULL DEFAULT pg_catalog.pg_backend_pid(),
                correlation_id uuid NOT NULL,
                actor_audit_id uuid NOT NULL,
                actor_valid_until_utc timestamptz NOT NULL,
                reserved_at_utc timestamptz NOT NULL DEFAULT pg_catalog.clock_timestamp(),
                asset_id uuid,
                installation_id uuid,
                opened_tree_version bigint,
                opened_recorded_at_utc timestamptz,
                completed_at_utc timestamptz,
                UNIQUE (account_id, key_digest),
                CHECK (pg_catalog.num_nulls(asset_id, installation_id, opened_tree_version,
                    opened_recorded_at_utc, completed_at_utc) IN (0, 5))
            );

            CREATE FUNCTION step5d_idempotency.guard_command() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $guard$
            BEGIN
                IF TG_OP = 'DELETE' OR OLD.completed_at_utc IS NOT NULL
                    OR ROW(NEW.command_id, NEW.account_id, NEW.key_digest, NEW.operation, NEW.terminal_id,
                        NEW.location_id, NEW.payload_version, NEW.payload_digest, NEW.original_session_id,
                        NEW.transaction_id, NEW.writer_pid, NEW.correlation_id, NEW.actor_audit_id,
                        NEW.actor_valid_until_utc, NEW.reserved_at_utc)
                    IS DISTINCT FROM ROW(OLD.command_id, OLD.account_id, OLD.key_digest, OLD.operation, OLD.terminal_id,
                        OLD.location_id, OLD.payload_version, OLD.payload_digest, OLD.original_session_id,
                        OLD.transaction_id, OLD.writer_pid, OLD.correlation_id, OLD.actor_audit_id,
                        OLD.actor_valid_until_utc, OLD.reserved_at_utc) THEN
                    RAISE EXCEPTION 'Command reservations and completed evidence are immutable.'
                        USING ERRCODE='23514', CONSTRAINT='command_ledger_immutable';
                END IF;
                NEW.completed_at_utc := pg_catalog.clock_timestamp();
                RETURN NEW;
            END;
            $guard$;
            CREATE TRIGGER command_ledger_immutable BEFORE UPDATE OR DELETE ON step5d_idempotency.command_ledger
                FOR EACH ROW EXECUTE FUNCTION step5d_idempotency.guard_command();

            CREATE FUNCTION step5d_idempotency.require_complete_command() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $complete$
            BEGIN
                -- Read the final row. The deferred INSERT event carries the original reservation.
                IF NOT EXISTS (
                    SELECT 1
                    FROM step5d_idempotency.command_ledger AS cmd
                    JOIN step5c_evidence.equipment_session_receipt AS receipt
                        ON receipt.transaction_id = cmd.transaction_id AND receipt.correlation_id = cmd.correlation_id
                        AND receipt.actor_audit_id = cmd.actor_audit_id AND receipt.account_id = cmd.account_id
                        AND receipt.session_id = cmd.original_session_id
                        AND receipt.actor_valid_until_utc = cmd.actor_valid_until_utc AND receipt.operation = cmd.operation
                        AND receipt.terminal_id = cmd.terminal_id AND receipt.location_id = cmd.location_id
                        AND receipt.asset_id = cmd.asset_id AND receipt.installation_id = cmd.installation_id
                    JOIN maintenance."AuditEvents" AS actor
                        ON actor."Id" = receipt.actor_audit_id AND actor."EventKind" = 1
                        AND actor."ActorAccountId" = receipt.account_id
                        AND actor."DatabaseTransactionId" = receipt.transaction_id
                        AND actor."CorrelationId" = receipt.correlation_id
                        AND actor."ActorValidUntilUtc" = receipt.actor_valid_until_utc
                    JOIN maintenance."AssetInstallations" AS opening
                        ON opening."Id" = cmd.installation_id AND opening."AssetId" = cmd.asset_id
                        AND opening."TerminalId" = cmd.terminal_id AND opening."LocationId" = cmd.location_id
                        AND opening."OpenedRecordedAtUtc" = cmd.opened_recorded_at_utc
                        AND opening."OpenedTreeVersion" = cmd.opened_tree_version
                        AND opening."InstallationNumber" = 1 AND opening."ClosedRecordedAtUtc" IS NULL
                    -- B2.7 enforces the rest of the audit bundle for each creation. The creation
                    -- events tie both targets to this command's transaction, rather than an older bundle.
                    JOIN maintenance."AuditEvents" AS asset_created
                        ON asset_created."EventKind" = 3 AND asset_created."TargetAssetId" = cmd.asset_id
                        AND asset_created."ActorAccountId" = cmd.account_id
                        AND asset_created."DatabaseTransactionId" = cmd.transaction_id
                        AND asset_created."CorrelationId" = cmd.correlation_id
                    JOIN maintenance."AuditEvents" AS installation_created
                        ON installation_created."EventKind" = 3 AND installation_created."TargetInstallationId" = cmd.installation_id
                        AND installation_created."ActorAccountId" = cmd.account_id
                        AND installation_created."DatabaseTransactionId" = cmd.transaction_id
                        AND installation_created."CorrelationId" = cmd.correlation_id
                    WHERE cmd.command_id = NEW.command_id AND cmd.completed_at_utc IS NOT NULL
                        AND cmd.transaction_id = pg_catalog.pg_current_xact_id()
                        AND cmd.writer_pid = pg_catalog.pg_backend_pid()
                ) THEN
                    RAISE EXCEPTION 'A command must complete with its exact transaction evidence.'
                        USING ERRCODE='23514', CONSTRAINT='command_ledger_complete';
                END IF;
                RETURN NULL;
            END;
            $complete$;
            CREATE CONSTRAINT TRIGGER command_ledger_complete AFTER INSERT ON step5d_idempotency.command_ledger
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                EXECUTE FUNCTION step5d_idempotency.require_complete_command();

            REVOKE ALL ON TABLE step5d_idempotency.command_ledger FROM PUBLIC;
            REVOKE ALL ON FUNCTION step5d_idempotency.guard_command(),
                step5d_idempotency.require_complete_command() FROM PUBLIC;
            GRANT USAGE ON SCHEMA step5d_idempotency TO mega_tests;
            GRANT SELECT ON step5d_idempotency.command_ledger TO mega_tests;
            GRANT INSERT (account_id, key_digest, operation, terminal_id, location_id, payload_version, payload_digest,
                original_session_id, correlation_id, actor_audit_id, actor_valid_until_utc)
                ON step5d_idempotency.command_ledger TO mega_tests;
            GRANT UPDATE (asset_id, installation_id, opened_tree_version, opened_recorded_at_utc)
                ON step5d_idempotency.command_ledger TO mega_tests;
            """);
    }

    internal static async Task<Guid?> TryReserveAsync(MaintenanceContext db, EquipmentCommandIdentity identity,
        RecordActorSession actor, CancellationToken ct)
    {
        if (identity.AccountId != actor.AccountId)
            throw new InvalidOperationException("A command reservation requires its account's validated session.");

        // RETURNING yields a command ID only when this transaction acquires the unique key.
        await using var command = InTransaction(db, """
            INSERT INTO step5d_idempotency.command_ledger
                (account_id, key_digest, operation, terminal_id, location_id, payload_version, payload_digest,
                 original_session_id, correlation_id, actor_audit_id, actor_valid_until_utc)
            SELECT proof."ActorAccountId", $2, $3, $4, $5, $6, $7,
                session."Id", proof."CorrelationId", proof."Id", proof."ActorValidUntilUtc"
            FROM maintenance.record_audit_assert_actor() AS proof
            JOIN public."UserSessions" AS session ON session."Id" = $8 AND session."UserId" = proof."ActorAccountId"
            WHERE proof."ActorAccountId" = $1 AND proof."DatabaseTransactionId" = pg_catalog.pg_current_xact_id()
                AND proof."ActorValidUntilUtc" = least(session."IdleExpiresAtUtc", session."AbsoluteExpiresAtUtc")
            ON CONFLICT (account_id, key_digest) DO NOTHING
            RETURNING command_id
            """, identity.AccountId, identity.KeyDigest, identity.Operation.Value, identity.TerminalId, identity.LocationId,
            identity.PayloadVersion, identity.PayloadDigest, actor.SessionId);
        return (Guid?)await command.ExecuteScalarAsync(ct);
    }

    internal static async Task<CommittedEquipmentCommand> CompleteAsync(MaintenanceContext db, Guid commandId,
        EquipmentCommitEvidence evidence, CancellationToken ct)
    {
        var registration = evidence.Registration;
        await using var command = InTransaction(db, $"""
            UPDATE step5d_idempotency.command_ledger
            SET asset_id = $2, installation_id = $3, opened_tree_version = $4, opened_recorded_at_utc = $5
            WHERE command_id = $1 AND completed_at_utc IS NULL AND account_id = $6 AND original_session_id = $7
                AND transaction_id = CAST($8 AS xid8) AND transaction_id = pg_catalog.pg_current_xact_id()
                AND correlation_id = $9 AND operation = $10 AND terminal_id = $11 AND location_id = $12
                AND writer_pid = $13 AND actor_valid_until_utc = $14
            RETURNING {ResultColumns}
            """, commandId, registration.AssetId, registration.InstallationId, evidence.OpenedTreeVersion,
            evidence.OpenedRecordedAtUtc, evidence.Actor.AccountId, evidence.Actor.SessionId,
            registration.TransactionId.ToString(CultureInfo.InvariantCulture), registration.CorrelationId,
            evidence.Operation.Value, evidence.TerminalId, evidence.LocationId, evidence.WriterPid, evidence.ActorValidUntilUtc);
        return await ReadResultAsync(command, ct)
            ?? throw new InvalidOperationException("Only the current transaction can complete its exact command reservation.");
    }

    internal static async Task<CommittedEquipmentCommand?> FindAsync(MaintenanceContext db, Guid accountId,
        string keyDigest, CancellationToken ct)
    {
        // After a unique-key wait, this separate statement sees the winner in a new READ COMMITTED snapshot.
        await using var command = InTransaction(db, $"""
            SELECT {ResultColumns} FROM step5d_idempotency.command_ledger
            WHERE account_id = $1 AND key_digest = $2 AND completed_at_utc IS NOT NULL
            """, accountId, keyDigest);
        return await ReadResultAsync(command, ct);
    }

    internal static async Task<bool> MatchesAsync(MaintenanceContext db, CommittedEquipmentCommand expected,
        Guid observedActorAuditId, CancellationToken ct)
    {
        var stored = await FindAsync(db, expected.Identity.AccountId, expected.Identity.KeyDigest, ct);
        return stored is not null && stored.ActorAuditId == observedActorAuditId && stored == expected;
    }

    private static NpgsqlCommand InTransaction(MaintenanceContext db, string sql, params object[] parameters)
    {
        var transaction = db.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction
            ?? throw new InvalidOperationException("The command ledger requires an existing fixture transaction.");
        var command = new NpgsqlCommand(sql, (NpgsqlConnection)db.Database.GetDbConnection(), transaction);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter);
        return command;
    }

    private static async Task<CommittedEquipmentCommand?> ReadResultAsync(NpgsqlCommand command, CancellationToken ct)
    {
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            return null;

        var commandId = reader.GetGuid(0);
        var identity = new EquipmentCommandIdentity(reader.GetGuid(1), reader.GetString(2), new(reader.GetString(3)),
            reader.GetGuid(4), reader.GetGuid(5), reader.GetInt32(6), reader.GetString(7));
        var actor = new RecordActorSession(identity.AccountId, reader.GetGuid(8));
        var registration = new EquipmentRegistration(reader.GetGuid(9), reader.GetGuid(10), reader.GetGuid(11),
            ulong.Parse(reader.GetString(12), CultureInfo.InvariantCulture));
        var evidence = new EquipmentCommitEvidence(registration, actor, identity.Operation, reader.GetInt32(13),
            identity.TerminalId, identity.LocationId, reader.GetInt64(14), reader.GetDateTime(15), reader.GetDateTime(16));
        return new(commandId, identity, evidence, reader.GetGuid(17));
    }
}
