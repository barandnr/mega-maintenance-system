using System.Globalization;
using System.Security.Cryptography;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static MegaMaintenance.IntegrationTests.ProtectedAuthorizationLockSpikeStore;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class EquipmentRegistrationCommandLedgerIntegrityTests(IdentityDatabaseFixture database)
{
    private const string Operation = "personnel.asset.create-and-install";
    private const string CompleteConstraint = "equipment_registration_command_complete";
    private const string ImmutableConstraint = "equipment_registration_command_immutable";
    private static readonly int[] CreationTargetKinds = [7, 8];

    private sealed record ActorProof(Guid AccountId, Guid SessionId, Guid AuditId, Guid CorrelationId, string TransactionId);
    private sealed record CommandScope(Guid TerminalId, Guid LocationId);
    private sealed record Equipment(Guid AssetId, Guid InstallationId);
    private sealed record CompletedCommand(Guid Id, ActorProof Actor, Equipment Equipment, DateTime CompletedAtUtc);
    private sealed record SqlExpression(string Value);

    [Fact]
    public async Task D226_D227_AccountAndDigestTogetherDetermineUniqueness()
    {
        await using var store = await CreateStoreAsync();
        var scope = PrimaryScope(store);
        var keyDigest = RandomNumberGenerator.GetBytes(32);
        var payloadDigest = RandomNumberGenerator.GetBytes(32);
        var first = await CommitCommandAsync(store, scope, keyDigest, payloadDigest);

        await using (var writer = await store.OpenOwnerAsync())
        await using (var transaction = await writer.BeginTransactionAsync())
        {
            var retry = await BeginActorAsync(store, writer);
            Assert.NotEqual(first.Actor.TransactionId, retry.TransactionId);
            foreach (var retryScope in new[] { scope, OtherScope(store) })
            {
                var error = await RejectStatementAsync(transaction, () => ReserveAsync(writer, retry, retryScope, keyDigest, payloadDigest));
                Assert.Equal("23505", error.SqlState);
                Assert.Equal("AK_EquipmentRegistrationCommands_AccountId_KeyDigest", error.ConstraintName);
            }
            await transaction.RollbackAsync();
        }

        var services = store.Authority.Records.Factory.Services;
        var user = await SessionTestAccounts.CreateAsync(services);
        var session = await SessionTestAccounts.InScope(services, provider => provider.GetRequiredService<IAuthenticationSessions>()
            .LoginAsync(user.UserName, SessionTestAccounts.Password));
        Assert.NotNull(session);
        var second = await CommitCommandAsync(store, scope, keyDigest, payloadDigest, session);

        await using var observer = await store.OpenAdminAsync();
        Assert.NotEqual(first.Id, second.Id);
        Assert.NotEqual(first.Actor.AccountId, second.Actor.AccountId);
        Assert.NotEqual(first.Actor.SessionId, second.Actor.SessionId);
        Assert.NotEqual(first.Actor.AuditId, second.Actor.AuditId);
        Assert.NotEqual(first.Actor.TransactionId, second.Actor.TransactionId);
        Assert.NotEqual(first.Equipment.AssetId, second.Equipment.AssetId);
        Assert.NotEqual(first.Equipment.InstallationId, second.Equipment.InstallationId);
        Assert.Equal(2L, await ReadAsync(observer, """
            SELECT count(*) FROM maintenance."EquipmentRegistrationCommands" WHERE "KeyDigest"=$1
            """, keyDigest));
        await AssertCommittedProofAsync(observer, first, scope, keyDigest, payloadDigest);
        await AssertCommittedProofAsync(observer, second, scope, keyDigest, payloadDigest);
    }

    [Fact]
    public async Task D228_D230_LedgerRejectsInvalidDigestsVersionsAndRequiredFields()
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer);
        var scope = PrimaryScope(store);
        var keyDigest = RandomNumberGenerator.GetBytes(32);
        var payloadDigest = RandomNumberGenerator.GetBytes(32);

        foreach (var column in new[] { "KeyDigest", "CanonicalPayloadDigest" })
        {
            foreach (var length in new[] { 0, 31, 33 })
            {
                var error = await RejectStatementAsync(transaction, () => ReserveAsync(writer, actor, scope, keyDigest,
                    payloadDigest, column, $"decode(repeat('00',{length}),'hex')"));
                Assert.Equal("23514", error.SqlState);
                Assert.Equal("CK_EquipmentCommands_Digests", error.ConstraintName);
            }
        }

        foreach (var column in new[] { "KeyContractVersion", "CanonicalPayloadVersion" })
        {
            foreach (var invalidVersion in new[] { "-1", "0", "2" })
            {
                var error = await RejectStatementAsync(transaction, () => ReserveAsync(writer, actor, scope, keyDigest,
                    payloadDigest, column, invalidVersion));
                Assert.Equal("23514", error.SqlState);
                Assert.Equal("CK_EquipmentCommands_Versions", error.ConstraintName);
            }
        }

        var operationError = await RejectStatementAsync(transaction, () => ReserveAsync(writer, actor, scope, keyDigest,
            payloadDigest, "OperationIdentifier", "'personnel.asset.other-operation'"));
        Assert.Equal("23514", operationError.SqlState);
        Assert.Equal("CK_EquipmentCommands_Operation", operationError.ConstraintName);

        string[] requiredColumns = ["CommandId", "AccountId", "KeyContractVersion", "KeyDigest", "OperationIdentifier", "TerminalId",
            "LocationId", "CanonicalPayloadVersion", "CanonicalPayloadDigest", "OriginalSessionId", "CorrelationId", "ActorAuditId"];
        foreach (var column in requiredColumns)
        {
            var error = await RejectStatementAsync(transaction, () => ReserveAsync(writer, actor, scope, keyDigest,
                payloadDigest, column, "NULL"));
            Assert.Equal("23502", error.SqlState);
            Assert.Equal(column, error.ColumnName);
        }

        var transactionError = await RejectStatementAsync(transaction, () => ReserveAsync(writer, actor, scope, keyDigest,
            payloadDigest, "DatabaseTransactionId", "NULL"));
        Assert.Equal("23514", transactionError.SqlState);
        Assert.Equal("equipment_registration_command_reservation", transactionError.ConstraintName);

        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task D231_IncompleteReservationCannotCommit()
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer);
        var id = await ReserveAsync(writer, actor, PrimaryScope(store), RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));

        await AssertCommitRejectedAsync(transaction);

        await using var observer = await store.OpenAdminAsync();
        await AssertUncommittedAsync(observer, id, actor, new(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task D232_D233_CompletedLedgerResultAndBusinessEvidenceShareTheTransactionOutcome(bool commit)
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer);
        var scope = PrimaryScope(store);
        var keyDigest = RandomNumberGenerator.GetBytes(32);
        var payloadDigest = RandomNumberGenerator.GetBytes(32);
        var id = await ReserveAsync(writer, actor, scope, keyDigest, payloadDigest);
        var equipment = await CreateEquipmentAsync(store, writer, scope);
        var completedAt = await CompleteAsync(writer, id, equipment);
        Assert.Equal(new long[] { 1, 1, 1, 2, 5 }, await CountRecordsAsync(writer, id, actor, equipment));
        await AssertUncommittedAsync(observer, id, actor, equipment);

        if (commit)
        {
            await transaction.CommitAsync();
            await AssertCommittedProofAsync(observer, new(id, actor, equipment, completedAt), scope, keyDigest, payloadDigest);
        }
        else
        {
            await transaction.RollbackAsync();
            await AssertUncommittedAsync(observer, id, actor, equipment);
        }
    }

    [Fact]
    public async Task D234_D235_CompletedIdentityEvidenceAndResultAreImmutable()
    {
        await using var store = await CreateStoreAsync();
        var scope = PrimaryScope(store);
        var other = OtherScope(store);
        var keyDigest = RandomNumberGenerator.GetBytes(32);
        var payloadDigest = RandomNumberGenerator.GetBytes(32);
        var command = await CommitCommandAsync(store, scope, keyDigest, payloadDigest);
        var records = store.Authority.Records;

        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        string[] updates = [
            "\"CommandId\"=gen_random_uuid()", "\"AccountId\"=gen_random_uuid()", "\"KeyContractVersion\"=2",
            "\"KeyDigest\"=decode(repeat('00',32),'hex')", "\"OperationIdentifier\"='personnel.asset.other-operation'",
            "\"CanonicalPayloadVersion\"=2", "\"CanonicalPayloadDigest\"=decode(repeat('00',32),'hex')",
            "\"OriginalSessionId\"=gen_random_uuid()", "\"DatabaseTransactionId\"=pg_current_xact_id()",
            "\"CorrelationId\"=gen_random_uuid()", "\"ActorAuditId\"=gen_random_uuid()",
            "\"CreatedAtUtc\"=\"CreatedAtUtc\"-interval '1 second'", "\"CompletedAtUtc\"=\"CompletedAtUtc\"+interval '1 second'"
        ];
        foreach (var update in updates)
            await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, $"""
                UPDATE maintenance."EquipmentRegistrationCommands" SET {update} WHERE "CommandId"=$1
                """, command.Id));

        await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, """
            UPDATE maintenance."EquipmentRegistrationCommands" SET "TerminalId"=$2, "LocationId"=$3 WHERE "CommandId"=$1
            """, command.Id, other.TerminalId, other.LocationId));
        await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, """
            UPDATE maintenance."EquipmentRegistrationCommands" SET "AssetId"=$2 WHERE "CommandId"=$1
            """, command.Id, records.Installations.AssetId));
        await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, """
            UPDATE maintenance."EquipmentRegistrationCommands" SET "InstallationId"=$2 WHERE "CommandId"=$1
            """, command.Id, records.InstallationId));
        await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, """
            DELETE FROM maintenance."EquipmentRegistrationCommands" WHERE "CommandId"=$1
            """, command.Id));
        await AssertImmutableAsync(transaction, () => ExecuteAsync(writer, """
            TRUNCATE maintenance."EquipmentRegistrationCommands"
            """));
        await transaction.CommitAsync();

        await using var observer = await store.OpenAdminAsync();
        await AssertCommittedProofAsync(observer, command, scope, keyDigest, payloadDigest);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task D236_MismatchedAssetOrInstallationScopePreventsCommit(bool mismatchAsset)
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer);
        var scope = PrimaryScope(store);
        var id = await ReserveAsync(writer, actor, mismatchAsset ? scope : OtherScope(store),
            RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
        var equipment = await CreateEquipmentAsync(store, writer, scope);
        var otherEquipment = mismatchAsset ? await CreateEquipmentAsync(store, writer, scope) : equipment;
        await CompleteAsync(writer, id, equipment with { AssetId = otherEquipment.AssetId });

        await AssertCommitRejectedAsync(transaction);

        await using var observer = await store.OpenAdminAsync();
        await AssertUncommittedAsync(observer, id, actor, equipment);
        await AssertUncommittedAsync(observer, id, actor, otherEquipment);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("maintenance.equipment_registration_command_complete")]
    [InlineData("ALL")]
    public async Task D236_RegistrationCannotCommitWithItsInitialInstallationClosed(string? immediateConstraints)
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        var scope = PrimaryScope(store);
        ActorProof actor;
        Guid id;
        Equipment equipment;
        await using (var transaction = await writer.BeginTransactionAsync())
        {
            actor = await BeginActorAsync(store, writer);
            id = await ReserveAsync(writer, actor, scope, RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
            equipment = await CreateEquipmentAsync(store, writer, scope);
            await CompleteAsync(writer, id, equipment);

            if (immediateConstraints is not null)
                await ExecuteAsync(writer, $"SET CONSTRAINTS {immediateConstraints} IMMEDIATE");

            await using var close = InstallationTestStore.CloseCommand(writer, equipment.AssetId, equipment.InstallationId);
            var error = await Assert.ThrowsAsync<PostgresException>(async () =>
            {
                await close.ExecuteNonQueryAsync();
                await transaction.CommitAsync();
            });
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
            Assert.Equal(CompleteConstraint, error.ConstraintName);
        }

        await using var observer = await store.OpenAdminAsync();
        await AssertUncommittedAsync(observer, id, actor, equipment);
    }

    [Fact]
    public async Task D236_RegisteredInstallationCanCloseInALaterAuthorizedTransaction()
    {
        await using var store = await CreateStoreAsync();
        var scope = PrimaryScope(store);
        var key = RandomNumberGenerator.GetBytes(32);
        var payload = RandomNumberGenerator.GetBytes(32);
        var command = await CommitCommandAsync(store, scope, key, payload);
        await using var observer = await store.OpenAdminAsync();
        await AssertCommittedProofAsync(observer, command, scope, key, payload);

        const string ledger = """
            SELECT to_jsonb(entry)::text FROM maintenance."EquipmentRegistrationCommands" entry WHERE "CommandId"=$1
            """;
        var before = Assert.IsType<string>(await ReadAsync(observer, ledger, command.Id));
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var closingActor = await BeginActorAsync(store, writer);
        Assert.NotEqual(command.Actor.TransactionId, closingActor.TransactionId);
        await using var close = InstallationTestStore.CloseCommand(writer, command.Equipment.AssetId, command.Equipment.InstallationId);
        await close.ExecuteNonQueryAsync();
        await transaction.CommitAsync();

        Assert.Equal(true, await ReadAsync(observer, """
            SELECT "ClosedRecordedAtUtc" IS NOT NULL FROM maintenance."AssetInstallations" WHERE "Id"=$1
            """, command.Equipment.InstallationId));
        Assert.Equal(before, await ReadAsync(observer, ledger, command.Id));
    }

    [Fact]
    public async Task D237_EarlierEquipmentAndEarlierAuditAreRejectedIndependently()
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var observer = await store.OpenAdminAsync();
        var scope = PrimaryScope(store);
        ActorProof oldActor;
        Equipment oldEquipment;
        await using (var prior = await writer.BeginTransactionAsync())
        {
            oldActor = await BeginActorAsync(store, writer);
            oldEquipment = await CreateEquipmentAsync(store, writer, scope);
            await prior.CommitAsync();
        }

        await using (var transaction = await writer.BeginTransactionAsync())
        {
            var actor = await BeginActorAsync(store, writer);
            Assert.NotEqual(oldActor.TransactionId, actor.TransactionId);
            var id = await ReserveAsync(writer, actor, scope, RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
            await CompleteAsync(writer, id, oldEquipment);

            await AssertCommitRejectedAsync(transaction);

            Assert.Equal(new long[] { 0, 1, 1, 2, 0 }, await CountRecordsAsync(observer, id, actor, oldEquipment));
        }

        await using (var transaction = await writer.BeginTransactionAsync())
        {
            var actor = await BeginActorAsync(store, writer);
            var oldAudit = actor with { AuditId = oldActor.AuditId, CorrelationId = oldActor.CorrelationId };
            var id = await ReserveAsync(writer, oldAudit, scope, RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
            var equipment = await CreateEquipmentAsync(store, writer, scope);
            await CompleteAsync(writer, id, equipment);

            await AssertCommitRejectedAsync(transaction);

            await AssertUncommittedAsync(observer, id, actor, equipment);
        }
    }

    [Fact]
    public async Task D238_SameTransactionAuditWithTheWrongEventKindCannotSubstituteForTheExactActorAudit()
    {
        await using var store = await CreateStoreAsync();
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer);
        var scope = PrimaryScope(store);
        var equipment = await CreateEquipmentAsync(store, writer, scope);
        var differentAuditId = Assert.IsType<Guid>(await ReadAsync(writer, """
            SELECT "Id" FROM maintenance."AuditEvents"
            WHERE "EventKind"=3 AND "TargetAssetId"=$1 AND "ActorAccountId"=$2 AND "CorrelationId"=$3
                AND "DatabaseTransactionId"=pg_current_xact_id()
            """, equipment.AssetId, actor.AccountId, actor.CorrelationId));
        Assert.NotEqual(actor.AuditId, differentAuditId);
        var id = await ReserveAsync(writer, actor with { AuditId = differentAuditId }, scope,
            RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));
        await CompleteAsync(writer, id, equipment);

        await AssertCommitRejectedAsync(transaction);

        await using var observer = await store.OpenAdminAsync();
        await AssertUncommittedAsync(observer, id, actor, equipment);
    }

    private async Task<InventoryReadAuditMigrationTestStore> CreateStoreAsync()
    {
        await using (var target = new NpgsqlConnection(database.ConnectionString))
        {
            await target.OpenAsync();
            Assert.Equal("180007", await ReadAsync(target, "SHOW server_version_num"));
        }

        var store = await InventoryReadAuditMigrationTestStore.CreateAsync(database.ConnectionString);
        try
        {
            await using var services = store.Authority.Records.Factory.Services.CreateAsyncScope();
            var db = services.ServiceProvider.GetRequiredService<MaintenanceContext>();
            await db.Database.OpenConnectionAsync();
            var connection = Assert.IsType<NpgsqlConnection>(db.Database.GetDbConnection());
            Assert.Matches("^mega_history_[a-f0-9]{32}_tests$", connection.Database);
            Assert.Equal("180007", await ReadAsync(connection, "SHOW server_version_num"));
            await db.Database.MigrateAsync();
            return store;
        }
        catch
        {
            await store.DisposeAsync();
            throw;
        }
    }

    private static CommandScope PrimaryScope(InventoryReadAuditMigrationTestStore store)
    {
        var installation = store.Authority.Records.Installations;
        return new(installation.TerminalId, installation.LocationId);
    }

    private static CommandScope OtherScope(InventoryReadAuditMigrationTestStore store)
    {
        var installation = store.Authority.Records.Installations;
        return new(installation.OtherTerminalId, installation.OtherLocationId);
    }

    private static async Task<ActorProof> BeginActorAsync(InventoryReadAuditMigrationTestStore store, NpgsqlConnection writer,
        SessionGrant? session = null)
    {
        session ??= store.Authority.Records.Session;
        var correlation = await store.Authority.Records.BeginActorAsync(writer, session);
        await using var command = Command(writer, """
            SELECT proof."Id", proof."DatabaseTransactionId"::text, proof."DatabaseTransactionId"=pg_current_xact_id()
            FROM maintenance.record_audit_assert_actor() AS proof
            JOIN public."UserSessions" AS session ON session."Id"=$2 AND session."UserId"=proof."ActorAccountId"
            WHERE proof."EventKind"=1 AND proof."ActorAccountId"=$1 AND proof."CorrelationId"=$3
                AND proof."ActorValidUntilUtc"=least(session."IdleExpiresAtUtc",session."AbsoluteExpiresAtUtc")
            """, session.User.Id, session.SessionId, correlation);
        await using var row = await command.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        Assert.True(row.GetBoolean(2));
        var proof = new ActorProof(session.User.Id, session.SessionId, row.GetGuid(0), correlation, row.GetString(1));
        Assert.False(await row.ReadAsync());
        return proof;
    }

    private static async Task<Guid> ReserveAsync(NpgsqlConnection writer, ActorProof actor, CommandScope scope,
        byte[] keyDigest, byte[] payloadDigest, string? overrideColumn = null, string? overrideExpression = null)
    {
        var values = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["AccountId"] = actor.AccountId,
            ["KeyContractVersion"] = (short)1,
            ["KeyDigest"] = keyDigest,
            ["OperationIdentifier"] = Operation,
            ["TerminalId"] = scope.TerminalId,
            ["LocationId"] = scope.LocationId,
            ["CanonicalPayloadVersion"] = (short)1,
            ["CanonicalPayloadDigest"] = payloadDigest,
            ["OriginalSessionId"] = actor.SessionId,
            ["CorrelationId"] = actor.CorrelationId,
            ["ActorAuditId"] = actor.AuditId
        };
        if (overrideColumn is not null && overrideExpression is not null)
            values[overrideColumn] = new SqlExpression(overrideExpression);

        var expressions = new List<string>();
        var parameters = new List<object>();
        foreach (var value in values.Values)
        {
            if (value is SqlExpression sql)
            {
                expressions.Add(sql.Value);
                continue;
            }
            parameters.Add(value);
            expressions.Add("$" + parameters.Count.ToString(CultureInfo.InvariantCulture));
        }

        var columns = string.Join(',', values.Keys.Select(column => $"\"{column}\""));
        return Assert.IsType<Guid>(await ReadAsync(writer, $"""
            INSERT INTO maintenance."EquipmentRegistrationCommands" ({columns})
            VALUES ({string.Join(',', expressions)}) RETURNING "CommandId"
            """, parameters.ToArray()));
    }

    private static async Task<Equipment> CreateEquipmentAsync(InventoryReadAuditMigrationTestStore store, NpgsqlConnection writer,
        CommandScope scope)
    {
        var assetId = Guid.NewGuid();
        await using var asset = AssetTestStore.InsertCommand(writer, assetId);
        Assert.Equal(1, await asset.ExecuteNonQueryAsync());
        await using var installation = store.Authority.Records.Installations.OpenCommand(writer, asset: assetId,
            terminal: scope.TerminalId, location: scope.LocationId);
        return new(assetId, Assert.IsType<Guid>(await installation.ExecuteScalarAsync()));
    }

    private static async Task<DateTime> CompleteAsync(NpgsqlConnection writer, Guid id, Equipment equipment) =>
        Assert.IsType<DateTime>(await ReadAsync(writer, """
            UPDATE maintenance."EquipmentRegistrationCommands" SET "AssetId"=$2, "InstallationId"=$3
            WHERE "CommandId"=$1 RETURNING "CompletedAtUtc"
            """, id, equipment.AssetId, equipment.InstallationId));

    private static async Task<CompletedCommand> CommitCommandAsync(InventoryReadAuditMigrationTestStore store, CommandScope scope,
        byte[] keyDigest, byte[] payloadDigest, SessionGrant? session = null)
    {
        await using var writer = await store.OpenOwnerAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        var actor = await BeginActorAsync(store, writer, session);
        var id = await ReserveAsync(writer, actor, scope, keyDigest, payloadDigest);
        var equipment = await CreateEquipmentAsync(store, writer, scope);
        var completedAt = await CompleteAsync(writer, id, equipment);
        await transaction.CommitAsync();
        return new(id, actor, equipment, completedAt);
    }

    private static async Task AssertCommittedProofAsync(NpgsqlConnection observer, CompletedCommand command, CommandScope scope,
        byte[] keyDigest, byte[] payloadDigest)
    {
        var actor = command.Actor;
        var equipment = command.Equipment;
        Assert.Equal(new long[] { 1, 1, 1, 2, 5 }, await CountRecordsAsync(observer, command.Id, actor, equipment));
        Assert.Equal(true, await ReadAsync(observer, """
            SELECT cmd."AccountId"=$2 AND cmd."OriginalSessionId"=$3 AND cmd."DatabaseTransactionId"=$4::xid8
                AND cmd."CorrelationId"=$5 AND cmd."ActorAuditId"=$6 AND cmd."KeyDigest"=$7 AND cmd."CanonicalPayloadDigest"=$8
                AND cmd."OperationIdentifier"=$9 AND cmd."KeyContractVersion"=1 AND cmd."CanonicalPayloadVersion"=1
                AND cmd."TerminalId"=$10 AND cmd."LocationId"=$11 AND cmd."AssetId"=$12 AND cmd."InstallationId"=$13
                AND cmd."CompletedAtUtc"=$14 AND cmd."CompletedAtUtc">=cmd."CreatedAtUtc"
                AND installation."AssetId"=$12 AND installation."TerminalId"=$10 AND installation."LocationId"=$11
                AND installation."InstallationNumber"=1 AND installation."ClosedRecordedAtUtc" IS NULL
                AND actor."EventKind"=1 AND actor."ActorAccountId"=$2 AND actor."DatabaseTransactionId"=$4::xid8
                AND actor."CorrelationId"=$5
            FROM maintenance."EquipmentRegistrationCommands" cmd
            JOIN maintenance."AssetInstallations" installation ON installation."Id"=cmd."InstallationId"
            JOIN maintenance."AuditEvents" actor ON actor."Id"=cmd."ActorAuditId"
            WHERE cmd."CommandId"=$1
            """, command.Id, actor.AccountId, actor.SessionId, actor.TransactionId, actor.CorrelationId, actor.AuditId,
            keyDigest, payloadDigest, Operation, scope.TerminalId, scope.LocationId, equipment.AssetId, equipment.InstallationId,
            command.CompletedAtUtc));
        Assert.Equal(CreationTargetKinds, Assert.IsType<int[]>(await ReadAsync(observer, """
            SELECT array_agg(responsibility."TargetKind" ORDER BY responsibility."TargetKind")
            FROM maintenance."RecordResponsibilities" responsibility
            JOIN maintenance."AuditEvents" creation ON creation."Id"=responsibility."CreationAuditEventId"
            JOIN maintenance."AuditEvents" mutation ON mutation."RelatedResponsibilityId"=responsibility."Id"
            WHERE responsibility."OriginKind"=2 AND responsibility."CreatedByAccountId"=$1
                AND creation."RelatedResponsibilityId"=responsibility."Id" AND creation."EventKind"=3 AND mutation."EventKind"=2
                AND creation."ActorAccountId"=$1 AND mutation."ActorAccountId"=$1
                AND creation."CorrelationId"=$2 AND mutation."CorrelationId"=$2
                AND creation."DatabaseTransactionId"=$3::xid8 AND mutation."DatabaseTransactionId"=$3::xid8
                AND ((responsibility."TargetKind"=7 AND responsibility."TargetAssetId"=$4
                    AND creation."TargetAssetId"=$4 AND mutation."TargetAssetId"=$4)
                  OR (responsibility."TargetKind"=8 AND responsibility."TargetInstallationId"=$5
                    AND creation."TargetInstallationId"=$5 AND mutation."TargetInstallationId"=$5))
            """, actor.AccountId, actor.CorrelationId, actor.TransactionId, equipment.AssetId, equipment.InstallationId)));
    }

    private static async Task<long[]> CountRecordsAsync(NpgsqlConnection observer, Guid commandId, ActorProof actor, Equipment equipment) =>
        Assert.IsType<long[]>(await ReadAsync(observer, """
            SELECT ARRAY[
                (SELECT count(*) FROM maintenance."EquipmentRegistrationCommands" WHERE "CommandId"=$1),
                (SELECT count(*) FROM maintenance."PhysicalAssets" WHERE "Id"=$2),
                (SELECT count(*) FROM maintenance."AssetInstallations" WHERE "Id"=$3),
                (SELECT count(*) FROM maintenance."RecordResponsibilities" WHERE "TargetAssetId"=$2 OR "TargetInstallationId"=$3),
                (SELECT count(*) FROM maintenance."AuditEvents" WHERE "CorrelationId"=$4 OR "DatabaseTransactionId"=$5::xid8)]
            """, commandId, equipment.AssetId, equipment.InstallationId, actor.CorrelationId, actor.TransactionId));

    private static async Task AssertUncommittedAsync(NpgsqlConnection observer, Guid commandId, ActorProof actor, Equipment equipment) =>
        Assert.Equal(new long[5], await CountRecordsAsync(observer, commandId, actor, equipment));

    private static async Task AssertCommitRejectedAsync(NpgsqlTransaction transaction)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => transaction.CommitAsync());
        Assert.Equal("23514", error.SqlState);
        Assert.Equal(CompleteConstraint, error.ConstraintName);
    }

    private static async Task<PostgresException> RejectStatementAsync(NpgsqlTransaction transaction, Func<Task> action)
    {
        await transaction.SaveAsync("invalid_statement");
        var error = await Assert.ThrowsAsync<PostgresException>(action);
        await transaction.RollbackAsync("invalid_statement");
        await transaction.ReleaseAsync("invalid_statement");
        return error;
    }

    private static async Task AssertImmutableAsync(NpgsqlTransaction transaction, Func<Task> statement)
    {
        var error = await RejectStatementAsync(transaction, statement);
        Assert.Equal("23514", error.SqlState);
        Assert.Equal(ImmutableConstraint, error.ConstraintName);
    }
}
