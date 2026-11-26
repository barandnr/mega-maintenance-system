using Npgsql;
using Xunit.Abstractions;
using static MegaMaintenance.IntegrationTests.InventoryReadAuditCapabilityFixture;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class ProtectedInventoryReadAuditCapabilityTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    [Theory]
    [InlineData(2, 2)]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(2, 3)]
    public async Task GuardedQueryCommitsOneTypedPairBeforePublishing(int rows, short readKind)
    {
        await using var fixture = await OpenFixture(rows: rows);
        await using var executor = await fixture.OpenExecutorAsync();
        await ExecuteAsync(executor, """
            SELECT set_config('c2b_fixture.result_count','999',false),set_config('c2b_fixture.actor','untrusted',false)
            """);
        var publication = new Publisher();
        await fixture.ReadAndPublishAsync(executor, publication, fixture.Request with { ReadKind = readKind }, async buffer =>
        {
            Assert.Equal(rows, buffer.Count);
            Assert.Null(publication.Result);
            await AssertCommittedAsync(fixture, 0);
        });

        var published = Assert.IsType<ReadResult>(publication.Result);
        Assert.Equal(readKind == 2 ? fixture.VisibleItems.Order().ToArray() : [], published.Items.Order().ToArray());
        Assert.Equal(rows, published.Count);
        Assert.Equal(CommitOutcome.Confirmed, publication.Outcome);
        await AssertCommittedAsync(fixture, 1);
        await using var observer = await fixture.Store.OpenAdminAsync();
        Assert.True(await ScalarAsync<bool>(observer, """
            SELECT d."ActorAccountId"=$2 AND d."ActorAccountId"=a."ActorAccountId"
                AND d."ActorAccountId"=p."ActorAccountId" AND a."EventKind"=1 AND p."EventKind"=17
                AND p."ActorKind"=2 AND p."Outcome"=2 AND p."ReasonCode"=0 AND p."AuthorityTargetKind"=0
                AND d."DatabaseTransactionId"=a."DatabaseTransactionId" AND d."DatabaseTransactionId"=p."DatabaseTransactionId"
                AND d."CorrelationId"=p."CorrelationId" AND d."CorrelationId"<>a."CorrelationId"
                AND d."ScopeTerminalId"=$3 AND d."ScopeTerminalId"=p."ScopeTerminalId"
                AND d."ScopeOrganizationId"=$4 AND d."ScopeOrganizationId"=p."ScopeOrganizationId"
                AND d."ScopeAssociationId"=$5 AND d."ReadKind"=$6 AND d."ResultCount"=$7
                AND d."OperationCode"=1 AND d."PolicyVersion"=1 AND d."ProjectionCode"=1 AND d."AccessMode"=1
                AND d."TargetKind"=0 AND d."TargetResourceId" IS NULL AND d."AsOfUtc" IS NULL
                AND d."ObservedAtUtc" BETWEEN a."RecordedAtUtc" AND p."RecordedAtUtc"
                AND octet_length(d."BindingDigest")=32
            FROM maintenance."InventoryReadAuditDetails" d
            JOIN maintenance."AuditEvents" p ON p."Id"=d."AuditEventId"
            JOIN maintenance."AuditEvents" a ON a."Id"=d."ActorValidationEventId"
            WHERE d."AuditEventId"=$1
            """, published.AuditId, fixture.Request.Account, fixture.Request.Terminal, fixture.Request.Organization,
            fixture.Request.Association, readKind, (long)rows));
        output.WriteLine($"T01/T14: restricted login, guarded SQL, SQLSTATE 00000, committed actor/parent/receipt 1/1/1, result count {rows}.");
    }

    [Theory]
    [InlineData("account-session", "28000")]
    [InlineData("revoked", "28000")]
    [InlineData("expired-session", "28000")]
    [InlineData("no-synthetic-proof", "42501")]
    [InlineData("terminal", "42501")]
    [InlineData("organization", "42501")]
    [InlineData("mixed-association", "42501")]
    [InlineData("operation", "42501")]
    [InlineData("projection", "42501")]
    [InlineData("mode", "42501")]
    [InlineData("read-kind", "42501")]
    [InlineData("authority-expired", "42501")]
    [InlineData("cycle", "42501")]
    [InlineData("missing", "42501")]
    [InlineData("source-revoked", "42501")]
    [InlineData("wrong-origin", "42501")]
    public async Task SignedRequestStillRequiresLiveActorCompleteScopeAndExactReadShape(string fault, string state)
    {
        var fixtureFault = fault switch
        {
            "no-synthetic-proof" => "no-proof",
            "source-revoked" => "revoked",
            "cycle" or "missing" or "wrong-origin" => fault,
            _ => "none"
        };
        await using var fixture = await OpenFixture(fixtureFault);
        var request = fixture.Request;
        switch (fault)
        {
            case "account-session":
                request = request with { Account = await fixture.Store.Authority.CreateAccountAsync() };
                break;
            case "revoked":
                await fixture.RevokeSessionAsync();
                break;
            case "expired-session":
                await fixture.ExpireSessionAsync();
                break;
            case "terminal":
                request = request with { Terminal = fixture.Store.Authority.Records.Installations.OtherTerminalId };
                break;
            case "organization":
                request = request with { Organization = fixture.OtherOrganization };
                break;
            case "mixed-association":
                request = request with { Association = fixture.OtherAssociation };
                break;
            case "operation":
                request = request with { Operation = 3 };
                break;
            case "projection":
                request = request with { Projection = 2 };
                break;
            case "mode":
                request = request with { Mode = 2 };
                break;
            case "read-kind":
                request = request with { ReadKind = 6 };
                break;
            case "authority-expired":
                await fixture.ExpireScopeAsync();
                break;
        }

        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        await RejectAsync(state, () => fixture.ReadAndPublishAsync(executor, publication, request));
        Assert.Equal(executor.ProcessID, await fixture.GetExecutorPidAsync(executor));
        Assert.Null(publication.Result);
        Assert.Equal(CommitOutcome.NotConfirmed, publication.Outcome);
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T05–T11/T32/T35: restricted login, signed {fault} input, SQLSTATE {state}, no committed audit or published rows.");
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("key")]
    [InlineData("payload")]
    [InlineData("version")]
    [InlineData("audience")]
    [InlineData("login")]
    [InlineData("deadline")]
    [InlineData("external-count")]
    public async Task EnvelopeRequiresCanonicalAuthenticatedBinding(string fault)
    {
        await using var fixture = await OpenFixture();
        await using var executor = await fixture.OpenExecutorAsync();
        await using var transaction = await executor.BeginTransactionAsync();
        var envelope = await fixture.CreateInvalidEnvelopeAsync(executor, fault);
        await RejectAsync("42501", () => ExecuteReadAsync(executor, envelope));
        await transaction.RollbackAsync();
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T13/T34: restricted login, {fault} envelope, SQLSTATE 42501, no committed audit.");
    }

    [Theory]
    [InlineData("same-transaction")]
    [InlineData("success-savepoint")]
    [InlineData("query-fault-savepoint")]
    public async Task ConsumedEnvelopeCannotBeReplayedOnSameBackendAndXid(string scenario)
    {
        var queryFault = scenario == "query-fault-savepoint";
        await using var fixture = await OpenFixture(queryFault ? "query" : "none");
        await using var executor = await fixture.OpenExecutorAsync();
        await using var transaction = await executor.BeginTransactionAsync();
        var issuer = fixture.LeaseIssuer;
        await transaction.SaveAsync("before_open");
        var challenge = await OpenChallengeAsync(executor);
        var envelope = issuer.Issue(challenge, fixture.Request);
        if (queryFault)
            await RejectAsync("23514", () => ExecuteReadAsync(executor, envelope));
        else
            Assert.Equal(2L, (await ExecuteReadAsync(executor, envelope)).Count);
        if (scenario != "same-transaction")
            await transaction.RollbackAsync("before_open");

        await using var observer = await fixture.Store.OpenAdminAsync();
        // The global last value is observable from another connection. With a single fixture executor it
        // pins consumption before the denied replay, even when the protected statement was rolled back.
        Assert.Equal(challenge.Nonce + 1, await ScalarAsync<long>(observer, "SELECT last_value FROM maintenance.inventory_read_attempt_nonce"));
        await RejectAsync("42501", () => ExecuteReadAsync(executor, envelope));
        if (scenario != "same-transaction")
        {
            await transaction.RollbackAsync("before_open");
            var fresh = await OpenChallengeAsync(executor);
            Assert.Equal(challenge.Xid, fresh.Xid);
            Assert.Equal(challenge.Backend, fresh.Backend);
            Assert.True(fresh.Nonce > challenge.Nonce);
            Assert.Throws<InvalidOperationException>(() => issuer.Issue(fresh, fixture.Request));
        }

        await transaction.RollbackAsync();
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T15/T16/T36: {scenario}, database nonce consumed before rollback; replay 42501, issuer refuses second envelope, no committed audit.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleEnvelopeCannotCrossBackendOrPoolLease(bool reusePool)
    {
        await using var fixture = await OpenFixture();
        await using var original = await fixture.OpenExecutorAsync(pooled: reusePool);
        Challenge challenge;
        Envelope envelope;
        await using (var transaction = await original.BeginTransactionAsync())
        {
            challenge = await OpenChallengeAsync(original);
            envelope = fixture.LeaseIssuer.Issue(challenge, fixture.Request);
            await transaction.RollbackAsync();
        }
        if (reusePool)
            await original.CloseAsync();
        await using var reused = await fixture.OpenExecutorAsync(pooled: reusePool);
        await using var retry = await reused.BeginTransactionAsync();
        var pid = await fixture.GetExecutorPidAsync(reused);
        if (reusePool)
            Assert.Equal(challenge.Backend, pid);
        else
            Assert.NotEqual(challenge.Backend, pid);
        await RejectAsync("42501", () => ExecuteReadAsync(reused, envelope));
        await retry.RollbackAsync();
        if (!reusePool)
        {
            // A test-only signed input lets this case reach currval on a new backend without
            // an issued nonce. The fixture must translate PostgreSQL 55000 to the same denial.
            await using var noChallenge = await reused.BeginTransactionAsync();
            var forged = challenge with
            {
                Backend = pid,
                Xid = await ScalarAsync<string>(reused, "SELECT pg_current_xact_id()::text"),
                DeadlineUs = await ScalarAsync<long>(reused,
                    "SELECT (extract(epoch FROM transaction_timestamp()+interval '15 seconds')*1000000)::bigint")
            };
            var forgedEnvelope = fixture.LeaseIssuer.Issue(forged, fixture.Request);
            await RejectAsync("42501", () => ExecuteReadAsync(reused, forgedEnvelope));
            await noChallenge.RollbackAsync();
        }
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T17/T18: physical backend reused={reusePool}, stale envelope SQLSTATE 42501, no committed audit.");
    }

    [Fact]
    public async Task AppendOwnerCannotReuseCommittedReceiptInAnotherTransaction()
    {
        await using var fixture = await OpenFixture();
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        await fixture.ReadAndPublishAsync(executor, publication, fixture.Request);
        var result = Assert.IsType<ReadResult>(publication.Result);
        await AssertCommittedAsync(fixture, 1);

        await using var append = await fixture.Store.OpenAdminAsync();
        await ExecuteAsync(append, "SET SESSION AUTHORIZATION mega_inventory_read_append_owner");
        await RejectAsync("42501", () => ExecuteAsync(append, "SELECT maintenance.append_inventory_read($1)", result.AuditId));
        await AssertCommittedAsync(fixture, 1);
        output.WriteLine("T17: append owner used the exact committed receipt in a later transaction, SQLSTATE 42501, original actor/parent/receipt stayed 1/1/1.");
    }

    [Theory]
    [InlineData("query", "23514", false)]
    [InlineData("immediate", "23514", false)]
    [InlineData("omit-receipt", "42501", false)]
    [InlineData("omit-parent", "23503", true)]
    [InlineData("rewrite-parent", "23514", true)]
    [InlineData("duplicate-actor", "23505", false)]
    [InlineData("stale-actor", "23514", false)]
    [InlineData("wrong-actor", "23514", false)]
    public async Task QueryAndAuditFaultsAbortEntireTransaction(string fault, string state, bool beforeCommit)
    {
        await using var fixture = await OpenFixture(fault);
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        var reachedBuffer = false;
        await RejectAsync(state, () => fixture.ReadAndPublishAsync(executor, publication, fixture.Request, async _ =>
        {
            reachedBuffer = true;
            Assert.Null(publication.Result);
            await AssertCommittedAsync(fixture, 0);
        }));

        Assert.Equal(beforeCommit, reachedBuffer);
        Assert.Equal(CommitOutcome.NotConfirmed, publication.Outcome);
        Assert.Null(publication.Result);
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T12/T20/T21/T23: {fault} fault, SQLSTATE {state}, precommit buffer reached={reachedBuffer}, no committed audit or published rows.");
    }

    [Fact]
    public async Task ProjectionOverflowCannotPublishAPartialReadOrAppendAudit()
    {
        await using var fixture = await OpenFixture(rows: 9);
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        await RejectAsync("54000", () => fixture.ReadAndPublishAsync(executor, publication, fixture.Request));
        Assert.Null(publication.Result);
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine("T33 synthetic bound: restricted login, protected query rejected with 54000, no partial result or committed audit.");
    }

    [Fact]
    public async Task RestrictedLoginCanCallOnlyFacadeAndCannotSupplyResultCountOrForgeReceipt()
    {
        await using var fixture = await OpenFixture();
        await using var executor = await fixture.OpenExecutorAsync();
        await using var runtime = await fixture.Store.OpenRuntimeAsync();
        await using var admin = await fixture.Store.OpenAdminAsync();
        Assert.True(await ScalarAsync<bool>(executor, """
            SELECT current_user=session_user AND rolcanlogin AND NOT (rolinherit OR rolcreaterole OR rolcreatedb
                OR rolreplication OR rolsuper OR rolbypassrls)
                AND NOT has_database_privilege(current_database(),'TEMP')
                AND NOT EXISTS (SELECT 1 FROM pg_auth_members WHERE member=r.oid OR roleid=r.oid)
            FROM pg_roles r WHERE rolname=current_user
            """));
        foreach (var sql in new[]
        {
            "SET ROLE mega_inventory_read_facade_owner",
            "SET ROLE mega_inventory_read_append_owner",
            "SELECT nextval('maintenance.inventory_read_attempt_nonce')",
            "SELECT maintenance.append_inventory_read(gen_random_uuid())",
            "SELECT maintenance.record_audit_begin_actor(gen_random_uuid(),gen_random_uuid())",
            "SELECT maintenance.record_audit_assert_actor()",
            "SELECT c2b_inventory_read_fixture.verify_tag(''::bytea,''::bytea)",
            "SELECT * FROM c2b_inventory_read_fixture.seal",
            "SELECT * FROM c2b_inventory_read_fixture.inventory",
            "INSERT INTO maintenance.\"InventoryReadAuditDetails\"(\"AuditEventId\") VALUES(gen_random_uuid())",
            "CREATE TEMP TABLE shadow_receipt(id uuid)"
        })
            await RejectAsync("42501", () => ExecuteAsync(executor, sql));
        await RejectAsync("42883", () => ExecuteAsync(executor,
            "SELECT * FROM c2b_inventory_read_fixture.execute_read(''::bytea,''::bytea,42::bigint)"));
        await RejectAsync("42501", () => OpenChallengeAsync(runtime));
        await RejectAsync("42501", () => ExecuteReadAsync(runtime, new Envelope([], [])));
        Assert.False(await ScalarAsync<bool>(admin, """
            SELECT EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                WHERE n.nspname LIKE 'pg_temp_%' AND c.relname='shadow_receipt')
            """));
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine("T12/T13/T27/T31/T34: actual restricted login and real runtime; internal/fixture privilege violations 42501, forged result-count overload 42883, no committed audit.");
    }

    [Fact]
    public async Task CommitWaitDoesNotPublishBeforePostgresAcknowledgesCommit()
    {
        await using var fixture = await OpenFixture("commit-lock");
        await using var executor = await fixture.OpenExecutorAsync();
        await using var blocker = await fixture.Store.OpenAdminAsync();
        await using var hold = await blocker.BeginTransactionAsync();
        await ExecuteAsync(blocker, "SELECT pg_advisory_xact_lock(882964065)");
        var publication = new Publisher();
        var pending = fixture.ReadAndPublishAsync(executor, publication, fixture.Request);
        try
        {
            await fixture.WaitForCommitBlockAsync(executor.ProcessID, blocker.ProcessID);
            Assert.False(pending.IsCompleted);
            Assert.Null(publication.Result);
            await AssertCommittedAsync(fixture, 0);
        }
        finally
        {
            await hold.RollbackAsync();
        }
        await pending;
        Assert.NotNull(publication.Result);
        Assert.Equal(CommitOutcome.Confirmed, publication.Outcome);
        await AssertCommittedAsync(fixture, 1);
        output.WriteLine("T22: PostgreSQL deferred COMMIT waited on advisory blocker, independent observer saw no uncommitted audit, publisher released only after acknowledgement.");
    }

    [Fact]
    public async Task TerminatedCommitConnectionDiscardsBufferAndDoesNotRetry()
    {
        await using var fixture = await OpenFixture("commit-lock");
        await using var executor = await fixture.OpenExecutorAsync();
        await using var blocker = await fixture.Store.OpenAdminAsync();
        await using var hold = await blocker.BeginTransactionAsync();
        await ExecuteAsync(blocker, "SELECT pg_advisory_xact_lock(882964065)");
        var publication = new Publisher();
        var pid = executor.ProcessID;
        var pending = fixture.ReadAndPublishAsync(executor, publication, fixture.Request);
        try
        {
            await fixture.WaitForCommitBlockAsync(pid, blocker.ProcessID);
            await using var control = await fixture.Store.OpenAdminAsync();
            Assert.True(await ScalarAsync<bool>(control, "SELECT pg_terminate_backend($1,5000)", pid));
        }
        finally
        {
            await hold.RollbackAsync();
        }

        var error = await Assert.ThrowsAnyAsync<NpgsqlException>(() => pending);
        Assert.True(error.SqlState is null or "57P01" || error.SqlState.StartsWith("08", StringComparison.Ordinal));
        Assert.Equal(CommitOutcome.Unknown, publication.Outcome);
        Assert.Null(publication.Result);
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T22: server terminated blocked COMMIT, SQLSTATE {error.SqlState ?? "none"}, outcome unknown to publisher, actual committed audit 0.");
    }

    [Theory]
    [InlineData(true, "57014")]
    [InlineData(false, "55P03")]
    public async Task CancelledOrTimedOutCommitDiscardsBuffer(bool cancel, string state)
    {
        await using var fixture = await OpenFixture("commit-lock");
        await using var executor = await fixture.OpenExecutorAsync();
        await using var blocker = await fixture.Store.OpenAdminAsync();
        await using var hold = await blocker.BeginTransactionAsync();
        await ExecuteAsync(blocker, "SELECT pg_advisory_xact_lock(882964065)");
        var publication = new Publisher();
        var pending = fixture.ReadAndPublishAsync(executor, publication, fixture.Request, async _ =>
        {
            if (!cancel) await ExecuteAsync(executor, "SET LOCAL lock_timeout='250ms'");
        });
        try
        {
            if (cancel)
            {
                await fixture.WaitForCommitBlockAsync(executor.ProcessID, blocker.ProcessID);
                await using var control = await fixture.Store.OpenAdminAsync();
                Assert.True(await ScalarAsync<bool>(control, "SELECT pg_cancel_backend($1)", executor.ProcessID));
            }
            await RejectAsync(state, () => pending);
        }
        finally
        {
            await hold.RollbackAsync();
        }
        Assert.Null(publication.Result);
        Assert.Equal(CommitOutcome.NotConfirmed, publication.Outcome);
        await AssertCommittedAsync(fixture, 0);
        output.WriteLine($"T22: {(cancel ? "server cancellation" : "COMMIT lock timeout")}, SQLSTATE {state}, no committed audit or published rows.");
    }

    [Fact]
    public async Task LostAcknowledgementDiscardsBufferEvenWhenAuditActuallyCommitted()
    {
        await using var fixture = await OpenFixture();
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        await Assert.ThrowsAsync<IOException>(() => fixture.ReadAndPublishAsync(executor, publication, fixture.Request,
            commit: async transaction =>
            {
                await transaction.CommitAsync();
                throw new IOException("Synthetic loss of COMMIT acknowledgement at the publisher boundary.");
            }));

        Assert.Equal(CommitOutcome.Unknown, publication.Outcome);
        Assert.Null(publication.Result);
        await AssertCommittedAsync(fixture, 1);
        output.WriteLine("T22: acknowledgement-loss injection after real database COMMIT, no SQLSTATE, actual committed actor/parent/receipt 1/1/1, no publication or retry.");
    }

    [Fact]
    public async Task CommitReturningNormallyAfterDatabaseRollbackCannotPublish()
    {
        await using var fixture = await OpenFixture();
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        await fixture.ReadAndPublishAsync(executor, publication, fixture.Request, async _ =>
        {
            // Npgsql 10 accepts PostgreSQL's ROLLBACK command tag in response to COMMIT here.
            // Absorb the explicit statement error to exercise the ambiguous-looking acknowledgement.
            await RejectAsync("22012", () => ExecuteAsync(executor, "SELECT 1 / 0"));
        });

        await AssertCommittedAsync(fixture, 0);
        Assert.Equal(CommitOutcome.NotConfirmed, publication.Outcome);
        Assert.Null(publication.Result);
        output.WriteLine("T22: PostgreSQL rolled back a failed transaction despite CommitAsync returning normally. Publisher observed no committed pair and discarded the buffer.");
    }

    [Theory]
    [InlineData("before-read")]
    [InlineData("during-query")]
    [InlineData("before-publication")]
    public async Task DeadlineIsCheckedBeforeReadAfterQueryAndAfterCommit(string stage)
    {
        await using var fixture = await OpenFixture(stage == "during-query" ? "slow-query" : "none", lifetimeMilliseconds: 1500);
        await using var executor = await fixture.OpenExecutorAsync();
        var publication = new Publisher();
        if (stage == "before-read")
        {
            await using var transaction = await executor.BeginTransactionAsync();
            var challenge = await OpenChallengeAsync(executor);
            var envelope = fixture.LeaseIssuer.Issue(challenge, fixture.Request);
            await ExecuteAsync(executor, "SELECT pg_sleep(1.6)");
            await RejectAsync("42501", () => ExecuteReadAsync(executor, envelope));
            await transaction.RollbackAsync();
        }
        else if (stage == "during-query")
            await RejectAsync("42501", () => fixture.ReadAndPublishAsync(executor, publication, fixture.Request));
        else
        {
            await fixture.ReadAndPublishAsync(executor, publication, fixture.Request, commit: async transaction =>
            {
                await transaction.CommitAsync();
                await Task.Delay(TimeSpan.FromMilliseconds(1600));
            });
            Assert.Equal(CommitOutcome.Confirmed, publication.Outcome);
        }

        Assert.Null(publication.Result);
        await AssertCommittedAsync(fixture, stage == "before-publication" ? 1 : 0);
        output.WriteLine($"T35: deadline expired {stage}, SQLSTATE {(stage == "before-publication" ? "00000" : "42501")}, no publication.");
    }

    private Task<InventoryReadAuditCapabilityFixture> OpenFixture(string fault = "none", int rows = 2, int lifetimeMilliseconds = 15000) =>
        CreateAsync(database.ConnectionString, fault, rows, lifetimeMilliseconds);

    private static async Task AssertCommittedAsync(InventoryReadAuditCapabilityFixture fixture, long expected)
    {
        await using var observer = await fixture.Store.OpenAdminAsync();
        var counts = await ScalarAsync<long[]>(observer, """
            SELECT ARRAY[(SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=1) - $1,
                         (SELECT count(*) FROM maintenance."AuditEvents" WHERE "EventKind"=17),
                         (SELECT count(*) FROM maintenance."InventoryReadAuditDetails")]
            """, fixture.InitialActorCount);
        Assert.Equal(new[] { expected, expected, expected }, counts);
    }

    private static async Task RejectAsync(string state, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(action);
        Assert.Equal(state, error.SqlState);
    }
}
