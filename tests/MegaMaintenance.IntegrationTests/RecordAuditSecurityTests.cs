using System.Data;
using System.Text.Json;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Identity;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class RecordAuditSecurityTests(IdentityDatabaseFixture database)
{
    [Theory]
    [InlineData("AuditEvents", "UPDATE", false)]
    [InlineData("AuditEvents", "DELETE", false)]
    [InlineData("AuditEvents", "TRUNCATE", false)]
    [InlineData("AuditEvents", "INSERT", false)]
    [InlineData("RecordResponsibilities", "UPDATE", false)]
    [InlineData("RecordResponsibilities", "DELETE", false)]
    [InlineData("RecordResponsibilities", "TRUNCATE", false)]
    [InlineData("RecordResponsibilities", "INSERT", false)]
    [InlineData("AuditEvents", "SELECT", true)]
    [InlineData("AuditEvents", "UPDATE", true)]
    [InlineData("AuditEvents", "DELETE", true)]
    [InlineData("AuditEvents", "TRUNCATE", true)]
    [InlineData("AuditEvents", "INSERT", true)]
    [InlineData("RecordResponsibilities", "SELECT", true)]
    [InlineData("RecordResponsibilities", "UPDATE", true)]
    [InlineData("RecordResponsibilities", "DELETE", true)]
    [InlineData("RecordResponsibilities", "TRUNCATE", true)]
    [InlineData("RecordResponsibilities", "INSERT", true)]
    public async Task EvidenceIsAppendOnlyAndRuntimeCannotReadOrChangeIt(string table, string operation, bool runtime)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync(runtime);
        var sql = operation switch
        {
            "SELECT" => $"SELECT * FROM maintenance.\"{table}\"",
            "UPDATE" => $"UPDATE maintenance.\"{table}\" SET \"Id\"=\"Id\" WHERE false",
            "DELETE" => $"DELETE FROM maintenance.\"{table}\" WHERE false",
            "INSERT" => $"INSERT INTO maintenance.\"{table}\"(\"Id\") VALUES(gen_random_uuid())",
            _ => $"TRUNCATE maintenance.\"{table}\"" + (runtime ? "" : " CASCADE")
        };
        await InstallationTestStore.AssertErrorAsync(connection, sql, "42501");
    }

    [Theory]
    [InlineData("maintenance.record_audit_begin_actor", "uuid,uuid")]
    [InlineData("maintenance.record_audit_assert_actor", "")]
    public async Task RuntimeHasNoFunctionOrSetRolePathToForgeActor(string name, string arguments)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var runtime = await store.OpenAsync(runtime: true);
        var call = arguments.Length == 0 ? $"SELECT {name}()" : $"SELECT {name}('{store.Session.User.Id}','{store.Session.SessionId}')";
        await InstallationTestStore.AssertErrorAsync(runtime, call, "42501");
        await InstallationTestStore.AssertErrorAsync(runtime, "SET ROLE mega_record_audit_writer", "42501");
    }

    [Theory]
    [InlineData("inactive")]
    [InlineData("mfa")]
    [InlineData("stamp")]
    [InlineData("revoked")]
    [InlineData("expired")]
    [InlineData("wrong-account")]
    [InlineData("missing-session")]
    public async Task TransactionActorRevalidatesActualA2StateAndRejectsInvalidOrMismatchedSessions(string condition)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        var account = store.Session.User.Id;
        var session = store.Session.SessionId;
        var change = condition switch
        {
            "inactive" => $"UPDATE public.\"AspNetUsers\" SET \"IsActive\"=false WHERE \"Id\"='{account}'",
            "mfa" => $"UPDATE public.\"AspNetUsers\" SET \"TwoFactorEnabled\"=true WHERE \"Id\"='{account}'",
            "stamp" => $"UPDATE public.\"AspNetUsers\" SET \"SecurityStamp\"='Synthetic changed stamp' WHERE \"Id\"='{account}'",
            "revoked" => $"UPDATE public.\"UserSessions\" SET \"RevokedAtUtc\"=clock_timestamp(),\"RevocationReason\"='Logout' WHERE \"Id\"='{session}'",
            "expired" => $"UPDATE public.\"UserSessions\" SET \"CreatedAtUtc\"=\"CreatedAtUtc\"-interval '9 hours',\"LastActivityAtUtc\"=\"LastActivityAtUtc\"-interval '9 hours',\"IdleExpiresAtUtc\"=\"IdleExpiresAtUtc\"-interval '9 hours',\"AbsoluteExpiresAtUtc\"=\"AbsoluteExpiresAtUtc\"-interval '9 hours' WHERE \"Id\"='{session}'",
            _ => "SELECT 1"
        };
        await HistoryTestSupport.ExecuteAsync(connection, change);
        if (condition == "wrong-account") account = Guid.NewGuid();
        if (condition == "missing-session") session = Guid.NewGuid();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var begin = new NpgsqlCommand($"SELECT maintenance.record_audit_begin_actor('{account}','{session}')", connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => begin.ExecuteNonQueryAsync());
        Assert.Equal("28000", error.SqlState);
        await transaction.RollbackAsync();
        Assert.DoesNotContain(await store.AuditsAsync(), row => row.EventKind == AuditEventKind.ActorValidated);
    }

    [Fact]
    public async Task ActorForeignKeyRestrictsDeletionAndA2SoftDeactivationPreservesEvidence()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        var id = Guid.NewGuid();
        await using (var connection = await store.OpenAsync())
        {
            await using var transaction = await connection.BeginTransactionAsync();
            await store.BeginActorAsync(connection);
            await using var insert = RecordAuditTestStore.InsertTerminal(connection, id);
            await insert.ExecuteNonQueryAsync();
            await transaction.CommitAsync();
            await HistoryTestSupport.ExecuteAsync(connection, $"DELETE FROM public.\"UserSessions\" WHERE \"UserId\"='{store.Session.User.Id}'");
            var deletion = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection,
                $"DELETE FROM public.\"AspNetUsers\" WHERE \"Id\"='{store.Session.User.Id}'"));
            Assert.Equal("23001", deletion.SqlState);
            Assert.True(deletion.ConstraintName is "FK_Responsibilities_Actor" or "FK_Audit_Actor");
            await using var fk = new NpgsqlCommand("""
                SELECT count(*) FROM pg_constraint WHERE conname IN ('FK_Responsibilities_Actor','FK_Audit_Actor') AND confdeltype='r'
                """, connection);
            Assert.Equal(2L, await fk.ExecuteScalarAsync());
        }
        var ids = (await store.AuditsAsync()).Select(row => row.Id).Order().ToArray();
        await using (var scope = store.Factory.Services.CreateAsyncScope())
        {
            Assert.Equal(AccountStorageError.None, await scope.ServiceProvider.GetRequiredService<IAccountStorage>().DeactivateAsync(store.Session.User.Id));
        }
        Assert.Equal(ids, (await store.AuditsAsync()).Select(row => row.Id).Order());
        Assert.Equal(store.Session.User.Id, Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetTerminalId == id).CreatedByAccountId);
    }

    [Fact]
    public async Task AuditHasNoTextPayloadOrSecretsAndC1StillHasNoPositiveAccessOrEndpoints()
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var scope = store.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<MaintenanceContext>();
        var forbidden = new[] { "password", "cookie", "sessionid", "csrf", "token", "connectionstring", "internalnote", "diagnostic", "payload" };
        foreach (var property in context.Model.FindEntityType(typeof(AuditEvent))!.GetProperties())
        {
            Assert.NotEqual(typeof(string), property.ClrType);
            Assert.DoesNotContain(forbidden, word => property.Name.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
        var json = JsonSerializer.Serialize(await store.AuditsAsync());
        Assert.DoesNotContain(SessionTestAccounts.Password, json, StringComparison.Ordinal);
        Assert.DoesNotContain(store.Session.SessionId.ToString(), json, StringComparison.Ordinal);
        Assert.DoesNotContain("Synthetic legacy organization", json, StringComparison.Ordinal);
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(new("audit.read")));
        Assert.Null(await services.GetRequiredService<IAuthorizationEvidenceReader>().ReadAsync(store.Session.User.Id, store.OrganizationId));
        Assert.Equal(17, context.Model.GetEntityTypes().Count());
        // Preserve the historical B2.7 schema boundary despite the newer EF model.
        await using var stageConnection = await store.OpenAsync();
        await using var stageTables = new NpgsqlCommand("SELECT count(*) FROM pg_tables WHERE schemaname='maintenance' AND tablename IN ('OrganizationTerminalAssociations','AccountOrganizationMemberships','AccountTerminalGrants','AccountPermissionGrants')", stageConnection);
        Assert.Equal(0L, await stageTables.ExecuteScalarAsync());
        Assert.Equal(7, store.Factory.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>().Endpoints.Count);
    }

    [Theory]
    [InlineData("target-kind")]
    [InlineData("missing-composite")]
    [InlineData("wrong-terminal")]
    [InlineData("duplicate")]
    public async Task TypedTargetChecksForeignKeysAndUniqueConstraintRejectForgedResponsibility(string invalid)
    {
        await using var store = await RecordAuditTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginActorAsync(connection);
        // Privileged fault injection only. Runtime cannot SET ROLE or INSERT either evidence table.
        await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_record_audit_writer");
        var kind = invalid == "target-kind" ? 99 : invalid == "missing-composite" ? 4 : 3;
        var terminal = invalid == "wrong-terminal" ? store.Installations.OtherTerminalId : store.Installations.TerminalId;
        var id = invalid is "duplicate" or "wrong-terminal" ? store.Installations.LocationId : Guid.NewGuid();
        var original = Assert.Single(await store.ResponsibilitiesAsync(), row => row.TargetKind == RecordTargetKind.Location
            && row.TargetLocationId == store.Installations.LocationId);
        await using var insert = new NpgsqlCommand($"""
            INSERT INTO maintenance."RecordResponsibilities"("Id","TargetKind","TargetTerminalId","TargetLocationId",
                "CreatedByAccountId","CreatedRecordedAtUtc","ObservedAtUtc","OriginKind","CreationAuditEventId")
            VALUES(gen_random_uuid(),{kind},'{terminal}','{id}','{store.Session.User.Id}',clock_timestamp(),clock_timestamp(),2,'{original.CreationAuditEventId}')
            """, connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync());
        Assert.Equal(invalid == "duplicate" ? "23505" : invalid is "wrong-terminal" ? "23503" : invalid == "target-kind" || invalid == "missing-composite" ? "23514" : "23503", error.SqlState);
        await transaction.RollbackAsync();
    }
}
