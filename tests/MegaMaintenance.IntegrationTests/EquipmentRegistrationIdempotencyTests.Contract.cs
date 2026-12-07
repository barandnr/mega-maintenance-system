using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Records;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;
using static MegaMaintenance.IntegrationTests.EquipmentRegistrationIdempotencyTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class EquipmentRegistrationIdempotencyTests
{
    [Fact]
    public async Task I05_SameKeyWithDifferentPayloadConflictsWithoutDisclosingTheOriginalResult()
    {
        await using var fixture = await CreateAsync(database);
        var request = new EquipmentRegistrationRequest("Caf\u00e9 Pump", "Synthetic Maker", "M-01", SerialNumberPresence.Provided, "SN-01");
        var key = fixture.NewKey();
        var initial = await fixture.ExecuteAsync(key, request);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);
        var command = Assert.IsType<CommittedEquipmentCommand>(initial.Command);

        EquipmentRegistrationRequest[] changes =
        [
            request with { DisplayName = "caf\u00e9 Pump" },
            request with { DisplayName = "Caf\u00e9 Pump " },
            request with { DisplayName = "Cafe\u0301 Pump" },
            request with { Manufacturer = null },
            request with { Model = "M-02" },
            request with { SerialNumber = "SN-02" }
        ];
        foreach (var changedRequest in changes)
        {
            var conflict = await fixture.ExecuteAsync(key, changedRequest);
            Assert.Equal(IdempotentEquipmentOutcome.Conflict, conflict.Outcome);
            Assert.Null(conflict.Command);
        }

        Assert.NotNull(await fixture.ConfirmAsync(command, CancellationToken.None));
        await AssertCommittedCountsAsync(fixture.Pilot, 1, CancellationToken.None);
    }

    [Fact]
    public async Task I06_UnauthorizedTerminalOrLocationCannotDiscoverAnExistingKey()
    {
        await using var fixture = await CreateAsync(database);
        var pilot = fixture.Pilot;
        var key = fixture.NewKey();
        var initial = await fixture.ExecuteAsync(key);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);

        var sameTerminalOtherLocation = await pilot.AddSameTerminalLocationAsync();
        (Guid Terminal, Guid Location)[] unauthorizedScopes =
        [
            (pilot.OtherTerminalId, pilot.LocationId),
            (pilot.TerminalId, sameTerminalOtherLocation),
            (pilot.OtherTerminalId, pilot.OtherLocationId)
        ];
        foreach (var (terminal, location) in unauthorizedScopes)
        {
            var existingKey = await fixture.ExecuteAsync(key, terminalId: terminal, locationId: location);
            var newKey = await fixture.ExecuteAsync(fixture.NewKey(terminal, location), terminalId: terminal, locationId: location);
            Assert.Equal(IdempotentEquipmentOutcome.Denied, existingKey.Outcome);
            Assert.Equal(newKey.Outcome, existingKey.Outcome);
            Assert.Null(existingKey.Command);
            Assert.Null(newKey.Command);
        }

        await AssertCommittedCountsAsync(pilot, 1, CancellationToken.None);
    }

    [Fact]
    public async Task I07_SameDigestInAnotherAccountHasSeparateReservationAndCannotDiscloseTheOriginal()
    {
        await using var fixture = await CreateAsync(database);
        var pilot = fixture.Pilot;
        var key = fixture.NewKey();
        var initial = await fixture.ExecuteAsync(key);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);
        var command = Assert.IsType<CommittedEquipmentCommand>(initial.Command);
        Assert.Equal(pilot.TargetActor.AccountId, command.Identity.AccountId);
        Assert.NotEqual(pilot.TargetActor.AccountId, pilot.OperatorActor.AccountId);

        // The bootstrap operator has a real A2 session and lacks the equipment grant for this scope.
        var reachedOwnReservation = false;
        var other = await fixture.ExecuteAsync(key, actor: pilot.OperatorActor, afterReservation: (_, _) =>
        {
            reachedOwnReservation = true;
            return Task.CompletedTask;
        });
        Assert.True(reachedOwnReservation);
        Assert.Equal(IdempotentEquipmentOutcome.Denied, other.Outcome);
        Assert.Null(other.Command);

        Assert.NotNull(await fixture.ConfirmAsync(command, CancellationToken.None));
        await AssertCommittedCountsAsync(pilot, 1, CancellationToken.None);
    }

    [Fact]
    public async Task I08_NewSessionReplayPreservesOriginalCommandReceiptAndAudit()
    {
        await using var fixture = await CreateAsync(database);
        var pilot = fixture.Pilot;
        var key = fixture.NewKey();
        var initial = await fixture.ExecuteAsync(key);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);
        var command = Assert.IsType<CommittedEquipmentCommand>(initial.Command);
        var originalActor = pilot.TargetActor;
        Assert.Equal(originalActor, command.Evidence.Actor);
        var newActor = await pilot.OpenSecondTargetSessionAsync();
        Assert.Equal(originalActor.AccountId, newActor.AccountId);
        Assert.NotEqual(originalActor.SessionId, newActor.SessionId);

        var ct = CancellationToken.None;
        await using var observer = await pilot.OpenObserverAsync();
        const string receiptSql = """
            SELECT to_jsonb(r)::text FROM step5c_evidence.equipment_session_receipt AS r
            WHERE account_id=$1 AND session_id=$2 AND correlation_id=$3
            """;
        const string auditSql = """
            SELECT jsonb_agg(to_jsonb(a) ORDER BY a."Id")::text FROM maintenance."AuditEvents" AS a
            WHERE a."CorrelationId"=$1 HAVING count(*)=5
            """;
        const string otherActorAuditsSql = """
            SELECT count(*) FROM maintenance."AuditEvents"
            WHERE "ActorAccountId"=$1 AND "CorrelationId"<>$2 AND "EventKind"=$3
            """;
        var correlation = command.Evidence.Registration.CorrelationId;
        var receiptBefore = await ReadAsync<string>(observer, receiptSql, ct, originalActor.AccountId, originalActor.SessionId, correlation);
        var auditBefore = await ReadAsync<string>(observer, auditSql, ct, correlation);
        var otherActorAuditsBefore = await ReadAsync<long>(observer, otherActorAuditsSql, ct,
            originalActor.AccountId, correlation, (short)AuditEventKind.ActorValidated);

        var replay = await fixture.ExecuteAsync(key, actor: newActor);
        Assert.Equal(IdempotentEquipmentOutcome.Replayed, replay.Outcome);
        var replayed = Assert.IsType<CommittedEquipmentCommand>(replay.Command);
        Assert.Equal(command.CommandId, replayed.CommandId);
        Assert.Equal(command.ActorAuditId, replayed.ActorAuditId);
        Assert.Equal(originalActor, replayed.Evidence.Actor);
        Assert.Equal(command.Evidence.Registration, replayed.Evidence.Registration);
        var originalResult = await fixture.ConfirmAsync(command, ct);
        Assert.NotNull(originalResult);
        Assert.Equal(originalResult, await fixture.ConfirmAsync(replayed, ct));

        Assert.Equal(receiptBefore, await ReadAsync<string>(observer, receiptSql, ct, originalActor.AccountId, originalActor.SessionId, correlation));
        Assert.Equal(auditBefore, await ReadAsync<string>(observer, auditSql, ct, correlation));
        Assert.Equal(otherActorAuditsBefore + 1, await ReadAsync<long>(observer, otherActorAuditsSql, ct,
            originalActor.AccountId, correlation, (short)AuditEventKind.ActorValidated));
        await AssertCommittedCountsAsync(pilot, 1, ct);
    }

    [Fact]
    public async Task I09_RevokedAuthorityDeniesReplayAndDoesNotDiscloseConflict()
    {
        await using var fixture = await CreateAsync(database);
        var key = fixture.NewKey();
        var request = CreateAndInstallPhysicalAssetTestSupport.DirectRegistration;
        var initial = await fixture.ExecuteAsync(key, request);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);
        var command = Assert.IsType<CommittedEquipmentCommand>(initial.Command);

        await fixture.Pilot.RevokeTargetSessionAsync();
        var revokedSessionReplay = await fixture.ExecuteAsync(key, request);
        Assert.Equal(IdempotentEquipmentOutcome.Denied, revokedSessionReplay.Outcome);
        Assert.Null(revokedSessionReplay.Command);
        var activeActor = await fixture.Pilot.OpenSecondTargetSessionAsync();
        Assert.Equal(IdempotentEquipmentOutcome.Replayed, (await fixture.ExecuteAsync(key, request, actor: activeActor)).Outcome);

        await fixture.Pilot.RevokeGrantAsync();
        var replay = await fixture.ExecuteAsync(key, request, actor: activeActor);
        var conflictingReplay = await fixture.ExecuteAsync(key, request with { Model = "Changed Model" }, actor: activeActor);
        Assert.Equal(IdempotentEquipmentOutcome.Denied, replay.Outcome);
        Assert.Equal(replay.Outcome, conflictingReplay.Outcome);
        Assert.Null(replay.Command);
        Assert.Null(conflictingReplay.Command);

        Assert.NotNull(await fixture.ConfirmAsync(command, CancellationToken.None));
        await AssertCommittedCountsAsync(fixture.Pilot, 1, CancellationToken.None);
    }

    [Fact]
    public async Task I10_JsonFormatAndOrderPreserveTypedPayloadWhileEnumValuesRemainDistinct()
    {
        await using var fixture = await CreateAsync(database);
        var compact = Assert.IsType<EquipmentRegistrationRequest>(CreateAndInstallPhysicalAssetHttpsTestSupport.DeserializeRequest(
            """{"displayName":"Caf\u00e9 Pump","manufacturer":null,"model":"M-01","serialNumberPresence":"Unknown","serialNumber":null}"""u8));
        var reordered = Assert.IsType<EquipmentRegistrationRequest>(CreateAndInstallPhysicalAssetHttpsTestSupport.DeserializeRequest(
            """
            {
                "serialNumberPresence": "Unknown",
                "model": "M-01",
                "displayName": "Café Pump"
            }
            """u8));
        Assert.Equal(compact, reordered);

        var key = fixture.NewKey();
        var initial = await fixture.ExecuteAsync(key, compact);
        var replay = await fixture.ExecuteAsync(key, reordered);
        Assert.Equal(IdempotentEquipmentOutcome.Created, initial.Outcome);
        Assert.Equal(IdempotentEquipmentOutcome.Replayed, replay.Outcome);
        var command = Assert.IsType<CommittedEquipmentCommand>(initial.Command);
        var replayed = Assert.IsType<CommittedEquipmentCommand>(replay.Command);
        Assert.Equal(command.CommandId, replayed.CommandId);
        Assert.Equal(command.Identity.PayloadVersion, replayed.Identity.PayloadVersion);
        Assert.Equal(command.Identity.PayloadDigest, replayed.Identity.PayloadDigest);

        var absent = await fixture.ExecuteAsync(key, compact with { SerialNumberPresence = SerialNumberPresence.Absent });
        Assert.Equal(IdempotentEquipmentOutcome.Conflict, absent.Outcome);
        Assert.Null(absent.Command);
        await AssertCommittedCountsAsync(fixture.Pilot, 1, CancellationToken.None);
    }

    [Fact]
    public async Task I11_DifferentKeysCanCreateDistinctAssetsWithTheSameSerial()
    {
        await using var fixture = await CreateAsync(database);
        var request = CreateAndInstallPhysicalAssetHttpsTestSupport.ValidRequest with { SerialNumber = "SYNTHETIC-SHARED-SERIAL" };
        var first = await fixture.ExecuteAsync(fixture.NewKey(), request);
        var second = await fixture.ExecuteAsync(fixture.NewKey(), request);
        Assert.Equal(IdempotentEquipmentOutcome.Created, first.Outcome);
        Assert.Equal(IdempotentEquipmentOutcome.Created, second.Outcome);
        var firstCommand = Assert.IsType<CommittedEquipmentCommand>(first.Command);
        var secondCommand = Assert.IsType<CommittedEquipmentCommand>(second.Command);
        Assert.NotEqual(firstCommand.CommandId, secondCommand.CommandId);
        var firstRegistration = firstCommand.Evidence.Registration;
        var secondRegistration = secondCommand.Evidence.Registration;
        Assert.NotEqual(firstRegistration.AssetId, secondRegistration.AssetId);
        Assert.NotEqual(firstRegistration.InstallationId, secondRegistration.InstallationId);

        var ct = CancellationToken.None;
        await using var observer = await fixture.Pilot.OpenObserverAsync();
        Assert.Equal(2L, await ReadAsync<long>(observer, """
            SELECT count(*) FROM maintenance."PhysicalAssets"
            WHERE "Id" IN ($1,$2) AND "SerialNumber"=$3 AND "SerialNumberPresence"=$4
            """, ct, firstRegistration.AssetId, secondRegistration.AssetId, request.SerialNumber!, (short)SerialNumberPresence.Provided));
        Assert.NotNull(await fixture.ConfirmAsync(firstCommand, ct));
        Assert.NotNull(await fixture.ConfirmAsync(secondCommand, ct));
        await AssertCommittedCountsAsync(fixture.Pilot, 2, ct);
    }

    [Fact]
    public async Task I15_ProductionHostHasNoIdempotencyRoute()
    {
        // Existing Package C test C17 verifies the production equipment route and BusinessAccess policy.
        var configuration = DataProtectionTests.CreateKeyConfiguration("valid");
        await using var production = new AuthApiFactory(database.ConnectionString, environment: "Production")
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        PilotAuthorityBootstrapTests.Start(production);

        var endpoints = production.Services.GetRequiredService<EndpointDataSource>().Endpoints;
        Assert.NotEmpty(endpoints);
        Assert.DoesNotContain(endpoints.OfType<RouteEndpoint>(), endpoint =>
            endpoint.RoutePattern.RawText?.Contains("idempotency", StringComparison.OrdinalIgnoreCase) == true);
    }
}
