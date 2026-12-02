using System.Data.Common;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static MegaMaintenance.IntegrationTests.CreateAndInstallPhysicalAssetRaceTestSupport;

namespace MegaMaintenance.IntegrationTests;

public sealed partial class CreateAndInstallPhysicalAssetRaceTests
{
    public enum IdentityMutation { Logout, Deactivation, SecurityStamp }

    [Theory]
    [InlineData(IdentityMutation.Logout, false)]
    [InlineData(IdentityMutation.Logout, true)]
    [InlineData(IdentityMutation.Deactivation, false)]
    [InlineData(IdentityMutation.Deactivation, true)]
    [InlineData(IdentityMutation.SecurityStamp, false)]
    [InlineData(IdentityMutation.SecurityStamp, true)]
    public async Task RealIdentityWriterAndEquipmentRegistrationSerializeInBothOrders(
        IdentityMutation mutation, bool registrationFirst)
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        var ct = deadline.Token;
        await using var observer = await OpenObserverAsync(pilot, ct);
        using var gate = new RaceGate();
        const string registrationName = "step5b_identity_registration";
        const string writerName = "step5b_identity_writer";
        var registrationHooks = new RegistrationRaceHooks(registrationName,
            (phase, connection, token) => registrationFirst && phase == RegistrationPhase.BeforeFinalCheck
                ? gate.PauseAsync(connection, token)
                : Task.CompletedTask);
        await using var writer = CreateIdentityWriter(pilot.ConnectionString, writerName,
            new IdentityWriterBarrier(registrationFirst ? null : gate));

        Task<EquipmentRegistration>? registration = null;
        Task? mutationTask = null;
        try
        {
            Task first;
            if (registrationFirst)
                first = registration = RegisterAsync();
            else
                first = mutationTask = MutateIdentityAsync(writer, pilot.TargetActor, mutation, ct);

            if (await Task.WhenAny(gate.Reached, first).WaitAsync(ct) == first)
            {
                await first;
                Assert.Fail("The first transaction completed without reaching the race barrier.");
            }
            var holder = await gate.Reached.WaitAsync(ct);
            if (registrationFirst && mutation == IdentityMutation.Logout)
            {
                // Isolate the second B2.7 lock; the full A2 revoke started below waits on the account first.
                var lockedSession = await Assert.ThrowsAsync<PostgresException>(() => ReadAsync<Guid>(observer, """
                    SELECT "Id" FROM public."UserSessions" WHERE "Id"=$1 AND "UserId"=$2 FOR NO KEY UPDATE NOWAIT
                    """, ct, pilot.TargetActor.SessionId, pilot.TargetActor.AccountId));
                Assert.Equal(PostgresErrorCodes.LockNotAvailable, lockedSession.SqlState);
                Assert.Contains("UserSessions", lockedSession.MessageText, StringComparison.Ordinal);
            }
            registration ??= RegisterAsync();
            mutationTask ??= MutateIdentityAsync(writer, pilot.TargetActor, mutation, ct);

            var waiter = await WaitForBackendAsync(observer, registrationFirst ? writerName : registrationName, ct);
            Assert.NotEqual(observer.ProcessID, holder.Pid);
            Assert.NotEqual(observer.ProcessID, waiter);
            var evidence = await WaitForBlockAsync(observer, waiter, holder.Pid, ct);
            // B2.7 takes account then session. The full A2 writer races first meet at the account row.
            var waitingSql = await ReadAsync<string>(observer,
                "SELECT query FROM pg_stat_activity WHERE pid=$1 AND datname=current_database()", ct, waiter);
            Assert.Contains(registrationFirst
                ? mutation == IdentityMutation.SecurityStamp ? "UPDATE \"AspNetUsers\"" : "FOR UPDATE"
                : "record_audit_begin_actor", waitingSql, StringComparison.Ordinal);
            await AssertIdentityBeforeCommitAsync(observer, pilot.TargetActor, ct);
            await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);

            gate.Release();
            await mutationTask;
            if (registrationFirst)
            {
                var committed = await registration;
                await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(pilot, committed);
            }
            else
            {
                await AssertActorFailureAsync(() => registration, "record_audit_begin_actor");
                await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);
            }

            await AssertIdentityAfterCommitAsync(observer, pilot.TargetActor, mutation, ct);
            await using var scope = writer.CreateAsyncScope();
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IAuthenticationSessions>()
                .ValidateAsync(pilot.TargetActor.AccountId, pilot.TargetActor.SessionId, userActivity: false, ct));
            await AssertActorFailureAsync(RegisterAsync, "record_audit_begin_actor");
            if (registrationFirst)
                await CreateAndInstallPhysicalAssetTests.AssertCommittedEquipmentAsync(pilot, await registration);
            else
                await CreateAndInstallPhysicalAssetTests.AssertNoEquipmentAsync(pilot);

            var scenario = mutation switch
            {
                IdentityMutation.Logout => registrationFirst ? "B04" : "B03",
                IdentityMutation.Deactivation => "B07",
                _ => "B08"
            };
            output.WriteLine($"{scenario} {mutation}, registration-first={registrationFirst}: holder pid={holder.Pid}, xid={holder.Xid}, waiter pid={waiter}. {evidence}");
        }
        finally
        {
            gate.Release();
            await deadline.CancelAsync();
            if (registration is not null)
                await Record.ExceptionAsync(() => registration);
            if (mutationTask is not null)
                await Record.ExceptionAsync(() => mutationTask);
        }

        Task<EquipmentRegistration> RegisterAsync() => pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId,
            race: registrationHooks, cancellationToken: ct);
    }

    private static ServiceProvider CreateIdentityWriter(string connectionString, string applicationName,
        IdentityWriterBarrier barrier)
    {
        var runtime = new NpgsqlConnectionStringBuilder(HistoryTestEnvironment.ApiRuntimeConnection(connectionString))
        {
            ApplicationName = applicationName,
            Pooling = false,
            CommandTimeout = 20
        };
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddIdentityStorage(runtime.ConnectionString);
        services.AddDbContext<IdentityStorageContext>(options => options.AddInterceptors(barrier));
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static async Task MutateIdentityAsync(IServiceProvider writer, RecordActorSession actor,
        IdentityMutation mutation, CancellationToken ct)
    {
        await using var scope = writer.CreateAsyncScope();
        var services = scope.ServiceProvider;
        switch (mutation)
        {
            case IdentityMutation.Logout:
                await services.GetRequiredService<IAuthenticationSessions>()
                    .RevokeAsync(actor.AccountId, actor.SessionId, allSessions: false, ct);
                break;
            case IdentityMutation.Deactivation:
                Assert.Equal(AccountStorageError.None,
                    await services.GetRequiredService<IAccountStorage>().DeactivateAsync(actor.AccountId, ct));
                break;
            case IdentityMutation.SecurityStamp:
                var context = services.GetRequiredService<IdentityStorageContext>();
                await using (var transaction = await context.Database.BeginTransactionAsync(ct))
                {
                    var user = await context.Users.SingleAsync(item => item.Id == actor.AccountId, ct);
                    var result = await services.GetRequiredService<UserManager<StoredUser>>().UpdateSecurityStampAsync(user);
                    Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Code)));
                    await transaction.CommitAsync(ct);
                }
                break;
        }
    }

    private static async Task AssertIdentityBeforeCommitAsync(NpgsqlConnection observer, RecordActorSession actor,
        CancellationToken ct)
    {
        Assert.True(await ReadAsync<bool>(observer, """
            SELECT u."IsActive" AND NOT u."TwoFactorEnabled" AND u."SecurityStamp"=s."SecurityStampAtIssue"
                AND s."RevokedAtUtc" IS NULL AND s."RevocationReason" IS NULL
                AND least(s."IdleExpiresAtUtc",s."AbsoluteExpiresAtUtc")>clock_timestamp()
            FROM public."AspNetUsers" u JOIN public."UserSessions" s ON s."UserId"=u."Id"
            WHERE u."Id"=$1 AND s."Id"=$2
            """, ct, actor.AccountId, actor.SessionId));
    }

    private static async Task AssertIdentityAfterCommitAsync(NpgsqlConnection observer, RecordActorSession actor,
        IdentityMutation mutation, CancellationToken ct)
    {
        Assert.True(await ReadAsync<bool>(observer, """
            SELECT NOT u."TwoFactorEnabled" AND least(s."IdleExpiresAtUtc",s."AbsoluteExpiresAtUtc")>clock_timestamp()
                AND CASE $3
                    WHEN 'Logout' THEN u."IsActive" AND u."SecurityStamp"=s."SecurityStampAtIssue"
                        AND s."RevokedAtUtc" IS NOT NULL AND s."RevocationReason"='Logout'
                    WHEN 'Deactivation' THEN NOT u."IsActive" AND u."DeactivatedAtUtc" IS NOT NULL
                        AND u."SecurityStamp"<>s."SecurityStampAtIssue"
                        AND s."RevokedAtUtc" IS NOT NULL AND s."RevocationReason"='Deactivated'
                    WHEN 'SecurityStamp' THEN u."IsActive" AND u."SecurityStamp"<>s."SecurityStampAtIssue"
                        AND s."RevokedAtUtc" IS NULL AND s."RevocationReason" IS NULL
                    ELSE false
                END
            FROM public."AspNetUsers" u JOIN public."UserSessions" s ON s."UserId"=u."Id"
            WHERE u."Id"=$1 AND s."Id"=$2
            """, ct, actor.AccountId, actor.SessionId, mutation.ToString()));
    }

    private sealed class IdentityWriterBarrier(RaceGate? beforeCommit) : DbTransactionInterceptor
    {
        public override async ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection,
            TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            // A writer waiting at its first row lock might otherwise have no assigned PostgreSQL transaction ID.
            await using var command = new NpgsqlCommand("SELECT set_config('lock_timeout','15s',true),pg_current_xact_id()",
                (NpgsqlConnection)connection, (NpgsqlTransaction)result);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (beforeCommit is not null)
                await beforeCommit.PauseAsync((NpgsqlConnection)transaction.Connection!, cancellationToken);
            return result;
        }
    }
}
