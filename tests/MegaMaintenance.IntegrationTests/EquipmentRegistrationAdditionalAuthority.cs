using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed record AuthorityGrantPair(Guid GrantId, Guid PermissionId);

// Opt-in extension of the verified D.2.1 scratch database. Step 5A keeps its singleton installer.
internal sealed class EquipmentRegistrationAdditionalAuthority
{
    private const string DefaultApprovalSelector = "SELECT * INTO STRICT a FROM step5a_pilot.approval;";
    private const string ScopedApprovalSelector = """
        SELECT approval.* INTO STRICT a
        FROM step5a_pilot.approval
        CROSS JOIN (SELECT NULLIF(current_setting('step5a_pilot.approved_grant_id', true), '')::uuid AS grant_id) selected
        WHERE approval.terminal_grant_id=selected.grant_id OR (selected.grant_id IS NULL AND approval.singleton);
        """;

    private readonly CreateAndInstallPhysicalAssetTestSupport pilot;
    private readonly Dictionary<(Guid AccountId, Guid TerminalId, Guid LocationId), AuthorityGrantPair> grants;

    private EquipmentRegistrationAdditionalAuthority(CreateAndInstallPhysicalAssetTestSupport pilot)
    {
        this.pilot = pilot;
        grants = new()
        {
            [(pilot.TargetActor.AccountId, pilot.TerminalId, pilot.LocationId)] = new(pilot.TerminalGrantId, pilot.PermissionId)
        };
    }

    internal static async Task<EquipmentRegistrationAdditionalAuthority> CreateAsync(
        CreateAndInstallPhysicalAssetTestSupport pilot, CancellationToken ct = default)
    {
        await using var observer = await pilot.OpenObserverAsync();
        await using var transaction = await observer.BeginTransactionAsync(ct);
        await using var definition = new NpgsqlCommand(
            "SELECT pg_get_functiondef('step5a_pilot.operator_approval(boolean)'::regprocedure)", observer, transaction);
        var existing = Assert.IsType<string>(await definition.ExecuteScalarAsync(ct));
        var selector = existing.IndexOf(DefaultApprovalSelector, StringComparison.Ordinal);
        if (selector < 0 || existing.LastIndexOf(DefaultApprovalSelector, StringComparison.Ordinal) != selector)
            throw new InvalidOperationException("The installed Step 5A approval selector differs from the expected definition.");

        await using var schema = new NpgsqlCommand("""
            ALTER TABLE step5a_pilot.approval
                DROP CONSTRAINT approval_pkey,
                DROP CONSTRAINT approval_singleton_check,
                ADD PRIMARY KEY (terminal_grant_id),
                ADD UNIQUE (permission_id);
            CREATE UNIQUE INDEX approval_one_default ON step5a_pilot.approval (singleton) WHERE singleton;
            """, observer, transaction);
        await schema.ExecuteNonQueryAsync(ct);
        await using var replace = new NpgsqlCommand(
            existing[..selector] + ScopedApprovalSelector + existing[(selector + DefaultApprovalSelector.Length)..], observer, transaction);
        await replace.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return new(pilot);
    }

    internal AuthorityGrantPair? GrantFor(ScopedEquipmentCommand command) =>
        grants.GetValueOrDefault((command.Actor.AccountId, command.TerminalId, command.LocationId));

    internal async Task<AuthorityGrantPair> AddAsync(RecordActorSession actor, Guid terminalId, Guid locationId,
        CancellationToken ct = default)
    {
        var scope = (actor.AccountId, terminalId, locationId);
        if (grants.ContainsKey(scope))
            throw new InvalidOperationException("This scratch account and exact scope already have an approval.");

        var pair = new AuthorityGrantPair(Guid.NewGuid(), Guid.NewGuid());
        await using (var observer = await pilot.OpenObserverAsync())
        {
            await using var approval = new NpgsqlCommand("""
                INSERT INTO step5a_pilot.approval
                    (singleton,operator_id,target_id,terminal_id,location_id,terminal_grant_id,permission_id,operation,ends)
                SELECT false,operator_id,$1,$2,$3,$4,$5,operation,ends
                FROM step5a_pilot.approval WHERE singleton
                """, observer);
            approval.Parameters.AddWithValue(actor.AccountId);
            approval.Parameters.AddWithValue(terminalId);
            approval.Parameters.AddWithValue(locationId);
            approval.Parameters.AddWithValue(pair.GrantId);
            approval.Parameters.AddWithValue(pair.PermissionId);
            Assert.Equal(1, await approval.ExecuteNonQueryAsync(ct));
        }

        var operation = CreateAndInstallPhysicalAssetTestSupport.Operation.Value;
        await ExecuteAuthorityAsync(pair, (db, token) => db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT step5a_pilot.grant_create({actor.AccountId},{terminalId},{locationId},{operation})", token), ct);
        grants.Add(scope, pair);
        return pair;
    }

    internal Task RevokeAsync(AuthorityGrantPair pair, CancellationToken ct = default)
    {
        if (!grants.ContainsValue(pair))
            throw new InvalidOperationException("The grant pair was not approved for this scratch fixture.");

        return ExecuteAuthorityAsync(pair, PilotAuthorityBootstrapTests.RevokeGrantInTransactionAsync, ct);
    }

    internal async Task AssertCommittedAsync(AuthorityGrantPair pair, Guid accountId, Guid terminalId, Guid locationId,
        bool revoked = false, CancellationToken ct = default)
    {
        await using var observer = await pilot.OpenObserverAsync();
        await using var evidence = new NpgsqlCommand("""
            SELECT EXISTS (
                SELECT 1 FROM step5a_pilot.approval approval
                JOIN maintenance."AccountTerminalGrants" terminal ON terminal."Id"=approval.terminal_grant_id
                JOIN maintenance."AccountPermissionGrants" permission
                    ON permission."Id"=approval.permission_id AND permission."TerminalGrantId"=terminal."Id"
                JOIN maintenance."AuditEvents" terminal_audit ON terminal_audit."TargetTerminalGrantId"=terminal."Id"
                JOIN maintenance."AuditEvents" permission_audit ON permission_audit."TargetPermissionGrantId"=permission."Id"
                    AND permission_audit."DatabaseTransactionId"=terminal_audit."DatabaseTransactionId"
                    AND permission_audit."CorrelationId"=terminal_audit."CorrelationId"
                JOIN maintenance."AuditEvents" actor ON actor."EventKind"=1
                    AND actor."DatabaseTransactionId"=terminal_audit."DatabaseTransactionId"
                    AND actor."CorrelationId"=terminal_audit."CorrelationId"
                WHERE approval.terminal_grant_id=$1 AND approval.permission_id=$2
                    AND approval.target_id=$3 AND terminal."AccountId"=$3
                    AND approval.terminal_id=$4 AND terminal."TerminalId"=$4
                    AND approval.location_id=$5 AND permission."ResourceId"=$5
                    AND approval.operation=$6 AND permission."OperationKey"=$6
                    AND approval.operator_id=$7 AND actor."ActorAccountId"=$7
                    AND terminal_audit."ActorAccountId"=$7 AND permission_audit."ActorAccountId"=$7
                    AND actor."ActorKind"=2 AND terminal_audit."ActorKind"=2 AND permission_audit."ActorKind"=2
                    AND terminal_audit."ScopeTerminalId"=$4 AND permission_audit."ScopeTerminalId"=$4
                    AND terminal_audit."AuthorityTargetKind"=2 AND permission_audit."AuthorityTargetKind"=3
                    AND permission_audit."AuthorityOperationCode"=12
                    AND terminal."AccountKind"=1 AND terminal."RoleCode"=5
                    AND terminal."SourceKind"=1 AND terminal."ScopeKind"=1 AND terminal."AccessMode"=1
                    AND terminal."ValidUntilUtc"=approval.ends AND permission."ValidUntilUtc"=approval.ends
                    AND permission."AssignmentKind"=1 AND permission."ResourceSelectorKind"=2
                    AND permission."ResourceKind"=2 AND NOT permission."MayDelegate"
                    AND CASE WHEN $8 THEN
                        terminal_audit."EventKind"=13 AND permission_audit."EventKind"=11
                        AND terminal."RevokedAtUtc"=permission."RevokedAtUtc"
                    ELSE
                        terminal_audit."EventKind"=12 AND permission_audit."EventKind"=10
                        AND terminal_audit."Id"=terminal."SourceAuditEventId"
                        AND permission_audit."Id"=permission."GrantAuditEventId"
                        AND terminal."RevokedAtUtc" IS NULL AND permission."RevokedAtUtc" IS NULL
                        AND approval.ends>clock_timestamp()
                    END)
            """, observer);
        evidence.Parameters.AddWithValue(pair.GrantId);
        evidence.Parameters.AddWithValue(pair.PermissionId);
        evidence.Parameters.AddWithValue(accountId);
        evidence.Parameters.AddWithValue(terminalId);
        evidence.Parameters.AddWithValue(locationId);
        evidence.Parameters.AddWithValue(CreateAndInstallPhysicalAssetTestSupport.Operation.Value);
        evidence.Parameters.AddWithValue(pilot.OperatorActor.AccountId);
        evidence.Parameters.AddWithValue(revoked);
        Assert.Equal(true, await evidence.ExecuteScalarAsync(ct));
    }

    private async Task ExecuteAuthorityAsync(AuthorityGrantPair pair,
        Func<MaintenanceContext, CancellationToken, Task<int>> mutation, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(pilot.ExecutorConnection).Options;
        await using var db = new MaintenanceContext(options);
        await new RecordAuditTransaction(db, new OperatorContext(pilot.OperatorActor)).ExecuteAsync(async token =>
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT set_config('step5a_pilot.approved_grant_id',{pair.GrantId.ToString("D")},true)", token);
            await mutation(db, token);
        }, cancellationToken: ct);
    }

    private sealed record OperatorContext(RecordActorSession Current) : IRecordActorContext;
}
