using System.Globalization;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MegaMaintenance.IntegrationTests;

internal static class EquipmentSessionReceipt
{
    internal static async Task InstallAsync(CreateAndInstallPhysicalAssetTestSupport pilot)
    {
        // The pilot has already verified and installed its fresh disposable database.
        await using var admin = await pilot.OpenObserverAsync();
        await HistoryTestSupport.ExecuteAsync(admin, """
            CREATE SCHEMA step5c_evidence;
            REVOKE ALL ON SCHEMA step5c_evidence FROM PUBLIC;
            CREATE TABLE step5c_evidence.equipment_session_receipt (
                transaction_id xid8 PRIMARY KEY,
                correlation_id uuid NOT NULL UNIQUE,
                actor_audit_id uuid NOT NULL UNIQUE,
                account_id uuid NOT NULL,
                session_id uuid NOT NULL,
                actor_valid_until_utc timestamptz NOT NULL,
                operation text NOT NULL,
                terminal_id uuid NOT NULL,
                location_id uuid NOT NULL,
                asset_id uuid NOT NULL,
                installation_id uuid NOT NULL
            );
            GRANT USAGE ON SCHEMA step5c_evidence TO mega_tests;
            GRANT SELECT, INSERT ON step5c_evidence.equipment_session_receipt TO mega_tests;
            """);
    }

    internal static async Task AppendAsync(MaintenanceContext db, RecordActorSession actor, OperationKey operation,
        Guid assetId, Guid installationId, CancellationToken ct)
    {
        // The same actor object was passed to RecordAuditTransaction. Its locked A2 pair and B2.7 proof
        // are still live here on that transaction. Derive the transaction, audit, and scope from PostgreSQL.
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO step5c_evidence.equipment_session_receipt
                (transaction_id,correlation_id,actor_audit_id,account_id,session_id,actor_valid_until_utc,
                 operation,terminal_id,location_id,asset_id,installation_id)
            SELECT proof."DatabaseTransactionId", proof."CorrelationId", proof."Id", proof."ActorAccountId",
                session."Id", proof."ActorValidUntilUtc", {operation.Value}, installation."TerminalId",
                installation."LocationId", installation."AssetId", installation."Id"
            FROM maintenance.record_audit_assert_actor() AS proof
            JOIN public."UserSessions" AS session ON session."Id"={actor.SessionId} AND session."UserId"=proof."ActorAccountId"
            JOIN maintenance."AssetInstallations" AS installation ON installation."Id"={installationId} AND installation."AssetId"={assetId}
            WHERE proof."DatabaseTransactionId"=pg_catalog.pg_current_xact_id() AND proof."ActorAccountId"={actor.AccountId}
                AND proof."ActorValidUntilUtc"=least(session."IdleExpiresAtUtc",session."AbsoluteExpiresAtUtc")
            """, ct);
        if (inserted != 1)
            throw new InvalidOperationException("The equipment receipt requires the writer's validated transaction actor.");
    }

    internal static Task<bool> MatchesAsync(MaintenanceContext observer, EquipmentCommitEvidence expected, Guid actorAuditId,
        CancellationToken ct)
    {
        var registration = expected.Registration;
        var xid = registration.TransactionId.ToString(CultureInfo.InvariantCulture);
        return observer.Database.SqlQuery<bool>($"""
            SELECT EXISTS (SELECT 1 FROM step5c_evidence.equipment_session_receipt
                WHERE transaction_id=CAST({xid} AS xid8) AND correlation_id={registration.CorrelationId}
                    AND actor_audit_id={actorAuditId} AND account_id={expected.Actor.AccountId} AND session_id={expected.Actor.SessionId}
                    AND actor_valid_until_utc={expected.ActorValidUntilUtc} AND operation={expected.Operation.Value}
                    AND terminal_id={expected.TerminalId} AND location_id={expected.LocationId}
                    AND asset_id={registration.AssetId} AND installation_id={registration.InstallationId}) AS "Value"
            """).SingleAsync(ct);
    }
}
