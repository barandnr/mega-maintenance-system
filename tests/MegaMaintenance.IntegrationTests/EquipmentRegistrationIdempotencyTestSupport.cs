using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

internal sealed class EquipmentRegistrationIdempotencyTestSupport(CreateAndInstallPhysicalAssetTestSupport pilot,
    EquipmentRegistrationAdditionalAuthority? additionalAuthority) : IAsyncDisposable
{
    internal CreateAndInstallPhysicalAssetTestSupport Pilot => pilot;
    internal EquipmentRegistrationAdditionalAuthority AdditionalAuthority =>
        additionalAuthority ?? throw new InvalidOperationException("This scratch fixture was created with a single authority.");

    internal static async Task<EquipmentRegistrationIdempotencyTestSupport> CreateAsync(IdentityDatabaseFixture database,
        TimeSpan? validity = null, bool withAdditionalAuthority = false)
    {
        var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database, validity: validity);
        try
        {
            await EquipmentSessionReceipt.InstallAsync(pilot);
            await EquipmentRegistrationCommandLedger.InstallAsync(pilot);
            return new(pilot, withAdditionalAuthority ? await EquipmentRegistrationAdditionalAuthority.CreateAsync(pilot) : null);
        }
        catch
        {
            await pilot.DisposeAsync();
            throw;
        }
    }

    internal string NewKey(Guid? terminalId = null, Guid? locationId = null, string? nonce = null) =>
        EquipmentRegistrationCommandKey.Create(CreateAndInstallPhysicalAssetTestSupport.Operation,
            terminalId ?? pilot.TerminalId, locationId ?? pilot.LocationId, nonce);

    internal async Task<IdempotentEquipmentResult> ExecuteAsync(string? key, EquipmentRegistrationRequest? request = null,
        RecordActorSession? actor = null, Guid? terminalId = null, Guid? locationId = null, string? applicationName = null,
        Func<RaceTransaction, CancellationToken, Task>? afterReservation = null, Action? beforeLedgerAccess = null,
        Guid? substitutedActorAuditId = null, CancellationToken ct = default)
    {
        var command = new ScopedEquipmentCommand(terminalId ?? pilot.TerminalId, locationId ?? pilot.LocationId,
            actor ?? pilot.TargetActor, CreateAndInstallPhysicalAssetTestSupport.Operation,
            request ?? CreateAndInstallPhysicalAssetTestSupport.DirectRegistration);
        var identity = Identify(command, key);
        if (identity is null)
            return new(IdempotentEquipmentOutcome.Denied);

        Guid? commandId = null;
        IdempotentEquipmentResult outcome = new(IdempotentEquipmentOutcome.Unconfirmed);

        async Task<bool> ReserveAsync(MaintenanceContext db, CancellationToken token)
        {
            beforeLedgerAccess?.Invoke();
            commandId = await EquipmentRegistrationCommandLedger.TryReserveAsync(db, identity, command.Actor, token);
            if (commandId is null) return false;
            if (afterReservation is not null)
            {
                var xid = await db.Database.SqlQueryRaw<string>("""SELECT pg_current_xact_id()::text AS "Value" """).SingleAsync(token);
                var pid = ((NpgsqlConnection)db.Database.GetDbConnection()).ProcessID;
                await afterReservation(new(pid, ulong.Parse(xid, CultureInfo.InvariantCulture)), token);
            }
            return true;
        }

        async Task ReadExistingAsync(MaintenanceContext db, CancellationToken token)
        {
            // ON CONFLICT can observe a row outside its original READ COMMITTED statement snapshot.
            // This separate statement runs after the wait and after live authorization.
            beforeLedgerAccess?.Invoke();
            var existing = await EquipmentRegistrationCommandLedger.FindAsync(db, identity.AccountId, identity.KeyDigest, token);
            if (existing is not null)
                outcome = existing.Identity == identity ? new(IdempotentEquipmentOutcome.Replayed, existing) : new(IdempotentEquipmentOutcome.Conflict);
        }

        async Task CompleteAsync(MaintenanceContext db, EquipmentCommitEvidence evidence, CancellationToken token)
        {
            beforeLedgerAccess?.Invoke();
            var completed = await EquipmentRegistrationCommandLedger.CompleteAsync(db, commandId!.Value, evidence, token);
            var expected = new CommittedEquipmentCommand(commandId.Value, identity, evidence, completed.ActorAuditId);
            if (completed != expected)
                throw new InvalidOperationException("Completed command evidence differs from the writer's command.");
            outcome = new(IdempotentEquipmentOutcome.Created, expected);
        }

        try
        {
            await pilot.RegisterCommandAsync(command, applicationName ?? "step5d-command",
                new(ReserveAsync, ReadExistingAsync, CompleteAsync), ct, additionalAuthority?.GrantFor(command));
        }
        catch (EquipmentRegistrationDeniedException)
        {
            return new(IdempotentEquipmentOutcome.Denied);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification
            && error.MessageText == "Validated transaction actor required.")
        {
            return new(IdempotentEquipmentOutcome.Denied);
        }

        if (outcome.Command is { } expected)
        {
            // Only the expected evidence is substituted for negative tests. Stored audit and ledger rows stay intact.
            var evidenceToConfirm = substitutedActorAuditId.HasValue
                ? expected with { ActorAuditId = substitutedActorAuditId.Value }
                : expected;
            if (await ConfirmAsync(evidenceToConfirm, ct, command.Actor, beforeLedgerAccess) is null)
                return new(IdempotentEquipmentOutcome.Unconfirmed);
        }
        return outcome;
    }

    internal Task<EquipmentRegistrationResponse?> ConfirmAsync(CommittedEquipmentCommand expected, CancellationToken ct,
        RecordActorSession? caller = null, Action? beforeLedgerAccess = null)
    {
        var accountId = (caller ?? pilot.TargetActor).AccountId;
        if (expected.Identity.AccountId != accountId || expected.Evidence.Actor.AccountId != accountId)
            return Task.FromResult<EquipmentRegistrationResponse?>(null);

        return CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(pilot, expected.Evidence, ct, (db, actorAuditId, token) =>
        {
            beforeLedgerAccess?.Invoke();
            return EquipmentRegistrationCommandLedger.MatchesAsync(db, expected, actorAuditId, token);
        });
    }

    internal static EquipmentCommandIdentity? Identify(ScopedEquipmentCommand command, string? key)
    {
        // Validate against the server-selected operation and request scope before starting a writer.
        var keyDigest = EquipmentRegistrationCommandKey.DigestForScope(key, command.Operation, command.TerminalId, command.LocationId);
        if (keyDigest is null)
            return null;

        const int payloadVersion = 1;
        var input = command.Request;
        ArgumentNullException.ThrowIfNull(input.DisplayName);
        var serialPresence = input.SerialNumberPresence ?? throw new ArgumentException("Serial number presence is required.", nameof(command));
        using var payload = new MemoryStream();
        using var fields = new BinaryWriter(payload, new UTF8Encoding(false, true), leaveOpen: true);
        fields.Write(payloadVersion);
        fields.Write(command.Operation.Value);
        fields.Write(command.TerminalId.ToByteArray(bigEndian: true));
        fields.Write(command.LocationId.ToByteArray(bigEndian: true));
        fields.Write(input.DisplayName);
        WriteOptional(fields, input.Manufacturer);
        WriteOptional(fields, input.Model);
        fields.Write((int)serialPresence);
        WriteOptional(fields, input.SerialNumber);
        fields.Flush();
        var payloadDigest = Convert.ToHexString(SHA256.HashData(payload.GetBuffer().AsSpan(0, checked((int)payload.Length))));
        return new(command.Actor.AccountId, keyDigest, command.Operation, command.TerminalId, command.LocationId, payloadVersion, payloadDigest);
    }

    private static void WriteOptional(BinaryWriter writer, string? value)
    {
        writer.Write(value is not null);
        if (value is not null) writer.Write(value);
    }

    public ValueTask DisposeAsync() => pilot.DisposeAsync();
}

internal enum IdempotentEquipmentOutcome { Created, Replayed, Conflict, Denied, Unconfirmed }

internal sealed record IdempotentEquipmentResult(IdempotentEquipmentOutcome Outcome, CommittedEquipmentCommand? Command = null);
