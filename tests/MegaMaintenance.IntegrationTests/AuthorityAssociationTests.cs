using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class AuthorityAssociationTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task AssociationAllowsSharedTerminalsButRejectsOverlapBackdatingAndBindingMutationAndReentryUsesNewIdentity()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        var original = await store.AssociationAsync(connection);
        var secondOrg = Guid.NewGuid();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            RESET ROLE;
            INSERT INTO maintenance."Organizations"("Id","DisplayName","CreatedAtUtc") VALUES('{secondOrg}','Synthetic shared organization',clock_timestamp());
            GRANT UPDATE ON maintenance."OrganizationTerminalAssociations" TO mega_record_audit_writer;
            SET LOCAL ROLE mega_record_audit_writer;
            """);
        var shared = await store.AssociationAsync(connection, secondOrg);
        Assert.NotEqual(original, shared);
        await AuthorityTestStore.RejectAsync(connection, $"""
            INSERT INTO maintenance."OrganizationTerminalAssociations"("Id","OrganizationId","TerminalId")
            VALUES(gen_random_uuid(),'{store.OrganizationId}','{store.TerminalId}')
            """, "23P01");
        foreach (var time in new[] { "statement_timestamp()-interval '1 microsecond'", "statement_timestamp()+interval '1 microsecond'", "'-infinity'::timestamptz" })
            await AuthorityTestStore.RejectAsync(connection, $"""
                INSERT INTO maintenance."OrganizationTerminalAssociations"("Id","OrganizationId","TerminalId","ValidFromUtc")
                VALUES(gen_random_uuid(),'{store.OrganizationId}','{store.Records.Installations.OtherTerminalId}',{time})
                """, "23514");
        foreach (var update in new[] { $"\"OrganizationId\"='{secondOrg}'", "\"ValidFromUtc\"=statement_timestamp()", "\"SourceEvidenceReference\"=gen_random_uuid()", "\"RecordedAtUtc\"=statement_timestamp()" })
            await AuthorityTestStore.RejectAsync(connection, $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET {update} WHERE \"Id\"='{original}'", "23514");
        await AuthorityTestStore.RejectAsync(connection, $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET \"ValidUntilUtc\"=statement_timestamp()-interval '1 second' WHERE \"Id\"='{original}'", "23514");
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET \"ValidUntilUtc\"=statement_timestamp() WHERE \"Id\"='{original}'");
        var reentry = await store.AssociationAsync(connection);
        Assert.NotEqual(original, reentry);
        await AuthorityTestStore.RejectAsync(connection, $"UPDATE maintenance.\"OrganizationTerminalAssociations\" SET \"ValidUntilUtc\"=NULL WHERE \"Id\"='{original}'", "23514");
        await transaction.CommitAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        var rows = await context.OrganizationTerminalAssociations.ToArrayAsync();
        Assert.Equal(3, rows.Length);
        Assert.NotNull(Assert.Single(rows, row => row.Id == original).ValidUntilUtc);
        Assert.Null(Assert.Single(rows, row => row.Id == reentry).ValidUntilUtc);
    }

    [Theory]
    [InlineData("skip-capture")]
    [InlineData("wrong-target")]
    [InlineData("wrong-actor")]
    [InlineData("wrong-transaction")]
    [InlineData("wrong-scope")]
    [InlineData("wrong-kind")]
    [InlineData("failure")]
    public async Task MissingOrForgedAuditRollsBackAssociationAndActorEvidence(string fault)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var connection = await store.OpenAsync();
        var otherActor = await store.CreateAccountAsync();
        var mutation = fault switch
        {
            "wrong-target" => "NEW.\"TargetAssociationId\":=gen_random_uuid();",
            "wrong-actor" => $"NEW.\"ActorAccountId\":='{otherActor}'::uuid;",
            "wrong-transaction" => "NEW.\"DatabaseTransactionId\":='1'::xid8;",
            "wrong-scope" => $"NEW.\"ScopeTerminalId\":='{store.Records.Installations.OtherTerminalId}'::uuid;",
            "wrong-kind" => "NEW.\"EventKind\":=2;",
            _ => "RAISE EXCEPTION 'Synthetic audit failure' USING ERRCODE='23514';"
        };
        if (fault == "skip-capture")
            await HistoryTestSupport.ExecuteAsync(connection, "ALTER TABLE maintenance.\"OrganizationTerminalAssociations\" DISABLE TRIGGER c1_authority_capture");
        else
            await HistoryTestSupport.ExecuteAsync(connection, $$"""
                CREATE FUNCTION maintenance.c1_synthetic_fault() RETURNS trigger LANGUAGE plpgsql AS $fault$
                BEGIN IF NEW."AuthorityTargetKind"=1 THEN {{mutation}} END IF; RETURN NEW; END;
                $fault$;
                CREATE TRIGGER zz_c1_synthetic_fault BEFORE INSERT ON maintenance."AuditEvents" FOR EACH ROW EXECUTE FUNCTION maintenance.c1_synthetic_fault();
                """);
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        var commitAttempted = false;
        var error = await Assert.ThrowsAsync<PostgresException>(async () =>
        {
            await store.AssociationAsync(connection);
            commitAttempted = true;
            await transaction.CommitAsync();
        });
        Assert.True(error.SqlState is "23503" or "23514");
        if (!commitAttempted) await transaction.RollbackAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<MaintenanceContext>();
        Assert.Empty(await context.OrganizationTerminalAssociations.ToArrayAsync());
        Assert.DoesNotContain(await context.AuditEvents.ToArrayAsync(), row => row.AuthorityTargetKind != 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AssociationOverlapUsesRealExclusionIndexWaitAndRespectsCommitOrRollback(bool firstCommits)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var first = await store.OpenAsync();
        await using var second = await store.OpenAsync();
        await using var a = await first.BeginTransactionAsync();
        await using var b = await second.BeginTransactionAsync();
        await store.BeginWriterAsync(first);
        await store.BeginWriterAsync(second);
        await store.AssociationAsync(first);
        var waiting = store.AssociationAsync(second);
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, second.ProcessID);
        Assert.False(waiting.IsCompleted);
        if (firstCommits)
        {
            await a.CommitAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => waiting);
            Assert.Equal("23P01", error.SqlState);
            await b.RollbackAsync();
        }
        else
        {
            await a.RollbackAsync();
            await waiting;
            await b.CommitAsync();
        }
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().OrganizationTerminalAssociations.ToArrayAsync());
    }

    [Fact]
    public async Task MembershipIsLifetimeCustomerBindingAndAccountKindCannotBeChangedThroughRawIdentityDml()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var customer = await store.CreateAccountAsync();
        var personnel = await store.CreateAccountAsync(AccountKind.MegaPersonnel);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.BeginWriterAsync(connection);
        await AuthorityTestStore.RejectAsync(connection, $"INSERT INTO maintenance.\"AccountOrganizationMemberships\"(\"AccountId\",\"OrganizationId\") VALUES('{personnel}','{store.OrganizationId}')", "23514");
        await AuthorityTestStore.MembershipAsync(connection, customer, store.OrganizationId);
        await AuthorityTestStore.RejectAsync(connection, $"INSERT INTO maintenance.\"AccountOrganizationMemberships\"(\"AccountId\",\"OrganizationId\") VALUES('{customer}','{store.OrganizationId}')", "23505");
        await HistoryTestSupport.ExecuteAsync(connection, $"UPDATE maintenance.\"AccountOrganizationMemberships\" SET \"RevokedAtUtc\"=statement_timestamp() WHERE \"AccountId\"='{customer}'");
        await AuthorityTestStore.RejectAsync(connection, $"INSERT INTO maintenance.\"AccountOrganizationMemberships\"(\"AccountId\",\"OrganizationId\") VALUES('{customer}','{store.OrganizationId}')", "23505");
        await AuthorityTestStore.RejectAsync(connection, $"UPDATE maintenance.\"AccountOrganizationMemberships\" SET \"RevokedAtUtc\"=NULL WHERE \"AccountId\"='{customer}'", "23514");
        await HistoryTestSupport.ExecuteAsync(connection, "RESET ROLE");
        await AuthorityTestStore.RejectAsync(connection, $"UPDATE public.\"AspNetUsers\" SET \"AccountKind\"=1 WHERE \"Id\"='{customer}'", "23514");
        await transaction.CommitAsync();
        await using var scope = store.Records.Factory.Services.CreateAsyncScope();
        var membership = await scope.ServiceProvider.GetRequiredService<MaintenanceContext>().AccountOrganizationMemberships.SingleAsync();
        Assert.Equal(customer, membership.AccountId);
        Assert.Equal(store.OrganizationId, membership.OrganizationId);
        Assert.NotNull(membership.RevokedAtUtc);
        Assert.True(membership.RecordedAtUtc <= membership.RevokedAtUtc);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompetingMembershipsSerializeOnTrustedTargetAccountAndCannotChangeOrganization(bool firstCommits)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var target = await store.CreateAccountAsync();
        await using var first = await store.OpenAsync();
        await using var second = await store.OpenAsync();
        await using var a = await first.BeginTransactionAsync();
        await using var b = await second.BeginTransactionAsync();
        await store.BeginWriterAsync(first);
        await store.BeginWriterAsync(second);
        await AuthorityTestStore.MembershipAsync(first, target, store.OrganizationId);
        var waiting = AuthorityTestStore.MembershipAsync(second, target, store.OrganizationId);
        await InstallationProtocolProofTests.WaitForLockAsync(store.ConnectionString, second.ProcessID);
        if (firstCommits)
        {
            await a.CommitAsync();
            var error = await Assert.ThrowsAsync<PostgresException>(() => waiting);
            Assert.Equal("23505", error.SqlState);
            await b.RollbackAsync();
        }
        else
        {
            await a.RollbackAsync();
            await waiting;
            await b.CommitAsync();
        }
    }
}
