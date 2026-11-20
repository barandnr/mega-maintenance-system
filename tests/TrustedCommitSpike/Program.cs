using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Npgsql;
using TrustedCommitSpike;

return await Exercise.RunAsync(args);

internal sealed class Exercise(NpgsqlDataSource admin, NpgsqlDataSource pool, NpgsqlConnectionStringBuilder runtime,
    ServerSigner signer, SyntheticActorSource actors, TestObservation observations, HttpClient client, MessageLog logs,
    string postgresLog)
{
    private static readonly ServerActor X = new(
        Guid.Parse("10000000-0000-0000-0000-000000000001"),
        Guid.Parse("20000000-0000-0000-0000-000000000001"),
        Guid.Parse("30000000-0000-0000-0000-000000000001"));
    private static readonly ServerActor Y = new(
        Guid.Parse("10000000-0000-0000-0000-000000000002"),
        Guid.Parse("20000000-0000-0000-0000-000000000002"),
        Guid.Parse("30000000-0000-0000-0000-000000000002"));
    private readonly List<string> httpMessages = [];
    private int passed;
    private int failed;

    internal static async Task<int> RunAsync(string[] arguments)
    {
        try
        {
            var run = Environment.GetEnvironmentVariable("MEGA_C1_C1A_ISOLATION");
            if (!Guid.TryParseExact(run, "N", out _) || arguments.Length != 2
                || Environment.GetEnvironmentVariable("MEGA_C1_C1A_ADMIN") is not { Length: > 0 } adminConnection)
                throw new InvalidOperationException("Use the isolated PostgreSQL runner.");
            var settings = new NpgsqlConnectionStringBuilder(adminConnection);
            Check(settings.Host == "127.0.0.1" && settings.Port >= 1024
                && settings.Database == "mega_c1_c1a_spike_tests" && settings.Username == "spike_test_admin"
                && !settings.Pooling, "Unsupported database, role, or connection.");
            await using var admin = NpgsqlDataSource.Create(settings.ConnectionString);
            await using var setup = await admin.OpenConnectionAsync();
            Check(await Pg.Value<string>(setup, """
                SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname=current_database()
                """) == "synthetic-c1-c1a-" + run, "Wrong isolation marker.");
            Check((await Pg.Value<string>(setup, "SHOW server_version_num")).StartsWith("18", StringComparison.Ordinal),
                "PostgreSQL 18 required.");
            Console.WriteLine("PostgreSQL: " + await Pg.Value<string>(setup, "SELECT version()"));

            var secret = RandomNumberGenerator.GetBytes(32);
            using var signer = new ServerSigner(secret);
            var runtimePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            await using (var transaction = await setup.BeginTransactionAsync())
            {
                await Pg.Execute(setup, await File.ReadAllTextAsync(arguments[0]));
                await Pg.Execute(setup, "INSERT INTO spike_data.verifier_key(id,secret) VALUES (1,$1)", secret);
                // Only a generated scratch credential is substituted. It is never written to stdout.
                await Pg.Execute(setup, $"ALTER ROLE spike_runtime PASSWORD '{runtimePassword}'");
                await transaction.CommitAsync();
            }

            var runtime = new NpgsqlConnectionStringBuilder(settings.ConnectionString)
            {
                Username = "spike_runtime",
                Password = runtimePassword,
                Pooling = true,
                MaxPoolSize = 1,
                CommandTimeout = 8,
                CancellationTimeout = 2000
            };
            await using var pool = NpgsqlDataSource.Create(runtime.ConnectionString);
            var actors = new SyntheticActorSource(X);
            var observations = new TestObservation();
            using var logs = new MessageLog();
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [] });
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(logs);
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Listen(IPAddress.Loopback, 0);
                options.AddServerHeader = false;
                options.Limits.MaxRequestBodySize = 4096;
            });
            builder.Services.AddSingleton<IServerActorSource>(actors);
            builder.Services.AddSingleton(observations);
            builder.Services.AddSingleton(new TrustedReader(pool, signer));
            builder.Services.AddSingleton<TestServer>();
            await using var app = builder.Build();
            app.MapPost("/inventory", (HttpContext context, TestServer server) => server.Handle(context));
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()), Timeout = TimeSpan.FromSeconds(12) };
            var suite = new Exercise(admin, pool, runtime, signer, actors, observations, client, logs, arguments[1]);
            await suite.RunCases();
            await app.StopAsync();
            Console.WriteLine($"Spike total: {suite.passed} passed, {suite.failed} failed.");
            return suite.failed == 0 ? 0 : 1;
        }
        catch (PostgresException error)
        {
            Console.Error.WriteLine($"Spike setup failed with SQLSTATE {error.SqlState}.");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Spike setup failed: {error.GetType().Name}.");
            return 1;
        }
    }

    private async Task RunCases()
    {
        await Test("HTTP waits for commit and the audit is durably visible", WaitsForCommit);
        await Test("HTTP body, query and header can't choose actor, operation or scope", UntrustedRequest);
        await Test("mismatched account/session and missing/inactive association/proof", InvalidActorAndScope);
        await Test("unsigned, expired and modified proof refused by PostgreSQL", InvalidProof);
        await Test("stale proof rejected on another connection or reused pool backend", StaleProof);
        await Test("raw SQL role has no signer/key and unsigned context cannot read", SqlWithoutSigner);
        await Test("immediate audit failure suppresses HTTP data", () => AuditFault("immediate", "23514", 0));
        await Test("deferred audit failure at commit discards a populated buffer", () => AuditFault("deferred", "23503", 1));
        await Test("deadline cancels an uncommitted buffered response", Deadline);
        await Test("HTTP disconnect before commit rolls back a buffered read", ClientDisconnect);
        await Test("HTTP disconnect while PostgreSQL commit is blocked", CommitCancellation);
        await Test("pre-header failure is sanitized and a started response is aborted", ResponseFailure);
        await Test("oversized projected field is rejected before staging HTTP data", BufferLimit);
        await Test("savepoint rolls back an isolated transaction marker", SavepointMarker);
        await Test("expired challenges accumulate, with bounded test traffic", ChallengeLifecycle);
        await Test("HTTP, ASP.NET and PostgreSQL logs contain no signing material", LeakCheck);
    }

    private async Task Test(string name, Func<Task> body)
    {
        try
        {
            await body();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (PostgresException error)
        {
            failed++;
            Console.WriteLine($"FAIL {name}: PostgreSQL SQLSTATE {error.SqlState}");
        }
        catch (Exception error)
        {
            failed++;
            var message = error is InvalidOperationException ? ": " + error.Message : "";
            Console.WriteLine($"FAIL {name}: {error.GetType().Name}{message}");
        }
        finally { actors.Current = X; }
    }

    private async Task WaitsForCommit()
    {
        var before = await AuditCount();
        var state = Observe(TestFault.HoldBeforeCommit);
        using var request = NewRequest();
        var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        await Wait(state.Ready.Task);
        Check(state.Buffered == 1 && !state.Committed && !pending.IsCompleted, "Headers were released before commit.");
        Check(await AuditCount() == before, "Another connection saw an uncommitted audit.");
        state.Release.TrySetResult(true);
        using var response = await pending;
        var body = await Capture(response);
        await Wait(state.Finished.Task);
        Check(response.StatusCode == HttpStatusCode.OK && body.Contains("Synthetic X display", StringComparison.Ordinal)
            && state.Committed && state.Outcome == "published", "Commit did not release the expected HTTP result.");
        Check(await AuditCount() == before + 1, "Read audit was not committed.");
    }

    private async Task UntrustedRequest()
    {
        Observe();
        using var request = new HttpRequestMessage(HttpMethod.Post,
            $"/inventory?account={Y.Account}&session={Y.Session}&scope={Y.Association}&operation=history")
        {
            Content = JsonContent.Create(new
            {
                actor = Y.Account,
                userId = Y.Account,
                sessionId = Y.Session,
                scope = Y.Association,
                projection = "private",
                operation = "history",
                savepoint = true
            })
        };
        request.Headers.Add("X-Actor", Y.Account.ToString());
        request.Headers.Add("X-Session", Y.Session.ToString());
        request.Headers.Add("X-Operation", "history");
        request.Headers.Add("Cookie", "actor=" + Y.Account.ToString("D"));
        using var response = await client.SendAsync(request);
        var body = await Capture(response);
        Check(response.StatusCode == HttpStatusCode.OK && body.Contains("Synthetic X display", StringComparison.Ordinal)
            && !body.Contains("Synthetic Y display", StringComparison.Ordinal), "Untrusted HTTP fields changed the read.");
        using var missingSigner = await client.PostAsync("/sign", null);
        Check(missingSigner.StatusCode == HttpStatusCode.NotFound, "Unexpected signing route.");
        await Capture(missingSigner);
        actors.Current = null;
        await ExpectSafe(HttpStatusCode.Unauthorized, "unauthenticated");
    }

    private async Task InvalidActorAndScope()
    {
        var before = await AuditCount();
        actors.Current = X with { Session = Y.Session };
        await ExpectSafe(HttpStatusCode.NotFound, "not_found");
        actors.Current = X with { Account = Y.Account };
        await ExpectSafe(HttpStatusCode.NotFound, "not_found");
        actors.Current = X with { Association = Guid.Empty };
        await ExpectSafe(HttpStatusCode.NotFound, "not_found");
        actors.Current = X with { Association = Y.Association };
        await ExpectSafe(HttpStatusCode.NotFound, "not_found");
        actors.Current = X;
        await WithOverride("UPDATE spike_data.associations SET active=$1 WHERE id=$2", false, true,
            () => ExpectSafe(HttpStatusCode.NotFound, "not_found"));
        await WithOverride("UPDATE spike_data.proofs SET valid=$1 WHERE association_id=$2", false, true,
            () => ExpectSafe(HttpStatusCode.NotFound, "not_found"));

        var withoutProof = Guid.NewGuid();
        await using var connection = await admin.OpenConnectionAsync();
        await Pg.Execute(connection, """
            INSERT INTO spike_data.associations(id,organization_id,terminal_id)
            SELECT $1,organization_id,terminal_id FROM spike_data.associations WHERE id=$2
            """, withoutProof, X.Association);
        await Pg.Execute(connection, """
            INSERT INTO spike_data.grants(id,account_id,association_id,asset_id,operation)
            SELECT gen_random_uuid(),account_id,$1,asset_id,operation
            FROM spike_data.grants WHERE association_id=$2
            """, withoutProof, X.Association);
        await Pg.Execute(connection, "INSERT INTO spike_data.audit_control VALUES ($1,'ok')", withoutProof);
        actors.Current = X with { Association = withoutProof };
        await ExpectSafe(HttpStatusCode.NotFound, "not_found");
        Check(await AuditCount() == before, "Denied context produced an audit for an allowed read.");
    }

    private async Task InvalidProof()
    {
        await using var connection = await OpenSeparate();
        Func<SignedRead, SignedRead>[] invalid =
        [
            proof => proof with { Tag = [] },
            proof => proof with { Actor = Y },
            proof => proof with { Actor = X with { Association = Y.Association } },
            proof => proof with { Operation = "history" },
            proof => proof with { Projection = "internal" },
            proof => signer.Issue(proof.Challenge, X, proof.Expires - 60)
        ];
        foreach (var change in invalid)
        {
            await using var transaction = await connection.BeginTransactionAsync();
            var proof = await FreshProof(connection);
            await Denied(() => TryRead(connection, change(proof)));
            await transaction.RollbackAsync();
        }
    }

    private async Task StaleProof()
    {
        SignedRead proof;
        int backend;
        await using (var lease = await pool.OpenConnectionAsync())
        await using (var transaction = await lease.BeginTransactionAsync())
        {
            backend = lease.ProcessID;
            proof = await FreshProof(lease);
            await transaction.CommitAsync();
        }
        await using (var separate = await OpenSeparate())
        {
            Check(separate.ProcessID != backend, "Cross-connection test used the same backend.");
            await Denied(() => TryRead(separate, proof));
        }
        await using var pooled = await pool.OpenConnectionAsync();
        Check(pooled.ProcessID == backend, "Pool did not reuse the physical backend.");
        await using var newTransaction = await pooled.BeginTransactionAsync();
        await Denied(() => TryRead(pooled, proof));
        await newTransaction.RollbackAsync();
        Console.WriteLine("  SQLSTATE 42501 on distinct connection and same pooled backend, new transaction.");
    }

    private async Task SqlWithoutSigner()
    {
        await using var connection = await OpenSeparate();
        await Denied(() => Pg.Execute(connection, "SELECT secret FROM spike_data.verifier_key WHERE false"));
        await using var transaction = await connection.BeginTransactionAsync();
        await Pg.Execute(connection, "SELECT set_config('spike.actor', $1, true)", X.Account.ToString("D"));
        var challenge = await Pg.Value<Guid>(connection, "SELECT spike_access.open_read()");
        var now = await Pg.Value<long>(connection, "SELECT floor(extract(epoch FROM clock_timestamp()))::bigint");
        var unsigned = new SignedRead(challenge, X, ServerSigner.InventoryRead, ServerSigner.MinimumProjection, now + 20, []);
        await Denied(() => TryRead(connection, unsigned));
        await transaction.RollbackAsync();
    }

    private async Task AuditFault(string mode, string sqlState, int buffered)
    {
        var before = await AuditCount();
        var challengeCount = await ChallengeCount();
        await WithOverride("UPDATE spike_data.audit_control SET mode=$1 WHERE association_id=$2", mode, "ok", async () =>
        {
            var state = await ExpectSafe(HttpStatusCode.ServiceUnavailable, "unavailable");
            Check(state.SqlState == sqlState && state.Buffered == buffered && !state.Committed, "Wrong audit failure boundary.");
        });
        Check(await AuditCount() == before && await ChallengeCount() == challengeCount, "Failed request affected committed DB state.");
        Console.WriteLine($"  SQLSTATE {sqlState}; buffered={buffered}; HTTP 503; no protected reply.");
    }

    private async Task Deadline()
    {
        var before = await AuditCount();
        var state = await ExpectSafe(HttpStatusCode.ServiceUnavailable, "unavailable", TestFault.HoldBeforeCommit);
        Check(state.Buffered == 1 && !state.Committed && await AuditCount() == before,
            "Deadline published or committed a buffered read.");
    }

    private async Task ClientDisconnect()
    {
        var before = await AuditCount();
        var state = Observe(TestFault.HoldBeforeCommit);
        using var request = NewRequest();
        using var disconnect = new CancellationTokenSource();
        var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, disconnect.Token);
        await Wait(state.Ready.Task);
        disconnect.Cancel();
        await Cancelled(pending);
        await Wait(state.Finished.Task);
        Check(state.Buffered == 1 && !state.Committed && state.Outcome == "client_disconnected"
            && await AuditCount() == before, "Disconnected read committed or was not classified.");
    }

    private async Task CommitCancellation()
    {
        var before = await AuditCount();
        await using var locker = await admin.OpenConnectionAsync();
        await using var blocker = await locker.BeginTransactionAsync();
        await Pg.Execute(locker, "SELECT id FROM spike_data.audit_gate WHERE id=1 FOR UPDATE");
        var state = Observe();
        using var request = NewRequest();
        using var disconnect = new CancellationTokenSource();
        var pending = client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, disconnect.Token);
        await Wait(state.Ready.Task);
        await WaitUntilBlocked(state.Backend, locker.ProcessID);
        Check(!pending.IsCompleted, "HTTP began before blocked commit completed.");
        disconnect.Cancel();
        await Cancelled(pending);
        await Wait(state.Finished.Task);
        await blocker.RollbackAsync();
        Check(state.Buffered == 1 && !state.Committed && state.Outcome == "client_disconnected"
            && await AuditCount() == before, "Cancelled commit left a visible response or durable audit.");
        Console.WriteLine("  pg_blocking_pids observed deferred FK lock at commit; HTTP disconnect cancelled it.");
    }

    private async Task ResponseFailure()
    {
        var before = await AuditCount();
        var first = await ExpectSafe(HttpStatusCode.ServiceUnavailable, "unavailable", TestFault.BeforeHeaders);
        Check(first.Committed && await AuditCount() == before + 1, "Post-commit pre-header fault evidence missing.");

        var second = Observe(TestFault.HoldAfterHeaders);
        using var request = NewRequest();
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Check(response.StatusCode == HttpStatusCode.OK && second.Committed, "Started response was not commit gated.");
        second.Release.TrySetResult(true);
        var aborted = false;
        try { await Capture(response); }
        catch (HttpRequestException) { aborted = true; }
        catch (IOException) { aborted = true; }
        await Wait(second.Finished.Task);
        Check(aborted && second.Outcome == "response_started_aborted" && await AuditCount() == before + 2,
            "Started response was not aborted with the commit preserved.");
    }

    private async Task BufferLimit()
    {
        var before = await AuditCount();
        await using var connection = await admin.OpenConnectionAsync();
        const string change = "UPDATE spike_data.assets SET display_name=$1 WHERE id='60000000-0000-0000-0000-000000000001'";
        await Pg.Execute(connection, change, new string('x', TrustedReader.MaxDisplayBytes + 1));
        try
        {
            var state = await ExpectSafe(HttpStatusCode.ServiceUnavailable, "unavailable");
            Check(!state.Committed && await AuditCount() == before, "Oversize fixture reached commit.");
        }
        finally { await Pg.Execute(connection, change, "Synthetic X display"); }
    }

    private async Task ChallengeLifecycle()
    {
        var before = await ChallengeCount();
        await using var connection = await OpenSeparate();
        var batch = new Guid[8];
        for (var index = 0; index < batch.Length; index++)
            batch[index] = await Pg.Value<Guid>(connection, "SELECT spike_access.open_read()");
        Check(await ChallengeCount() == before + batch.Length, "Unused committed challenges did not persist.");
        await using var transaction = await connection.BeginTransactionAsync();
        var challenge = await Pg.Value<Guid>(connection, "SELECT spike_access.open_read()");
        await Task.Delay(TimeSpan.FromSeconds(31));
        await using (var observer = await admin.OpenConnectionAsync())
        {
            Check(await Pg.Value<long>(observer, """
                SELECT count(*) FROM spike_data.challenges WHERE id=ANY($1) AND deadline<=clock_timestamp()
                """, default, batch) == batch.Length,
                "Expired committed challenges were not observable.");
        }
        var now = await Pg.Value<long>(connection, "SELECT floor(extract(epoch FROM clock_timestamp()))::bigint");
        await Denied(() => TryRead(connection, signer.Issue(challenge, X, now + 20)));
        await transaction.RollbackAsync();
        Check(await ChallengeCount() == before + batch.Length, "Expiry should not be reported as cleanup.");
        Console.WriteLine("  Eight bounded challenge calls persisted after expiry; fresh proof for expired challenge refused.");
    }

    private async Task SavepointMarker()
    {
        await using var connection = await admin.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await Pg.Execute(connection, "CREATE TEMP TABLE savepoint_marker(used boolean NOT NULL)");
        await Pg.Execute(connection, "INSERT INTO savepoint_marker VALUES (false)");
        await transaction.SaveAsync("marker");
        await Pg.Execute(connection, "UPDATE savepoint_marker SET used=true");
        await transaction.RollbackAsync("marker");
        Check(!await Pg.Value<bool>(connection, "SELECT used FROM savepoint_marker"), "Marker survived savepoint rollback.");
        await transaction.RollbackAsync();
    }

    private async Task LeakCheck()
    {
        Check(httpMessages.All(text => !signer.ContainsSigningMaterial(text)
                && !text.Contains("Set-Cookie", StringComparison.OrdinalIgnoreCase)),
            "HTTP exposed signing material or a cookie.");
        Check(logs.Messages.All(text => !signer.ContainsSigningMaterial(text)
                && !text.Contains("Synthetic X display", StringComparison.Ordinal)
                && !text.Contains("Synthetic Y display", StringComparison.Ordinal)
                && !text.Contains("Fixture exception detail", StringComparison.Ordinal)),
            "Log contained signing material, row data or exception detail.");
        await using var stream = File.Open(postgresLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var databaseLog = await reader.ReadToEndAsync();
        Check(!signer.ContainsSigningMaterial(databaseLog)
            && !databaseLog.Contains("Synthetic X display", StringComparison.Ordinal)
            && !databaseLog.Contains("Synthetic Y display", StringComparison.Ordinal),
            "PostgreSQL log contained signing material or protected rows.");
    }

    private async Task<RequestObservation> ExpectSafe(HttpStatusCode status, string reason, TestFault fault = TestFault.None)
    {
        var state = Observe(fault);
        using var request = NewRequest();
        using var response = await client.SendAsync(request);
        var body = await Capture(response);
        await Wait(state.Finished.Task);
        Check(response.StatusCode == status && body == "{\"error\":\"" + reason + "\"}"
            && response.Headers.CacheControl?.NoStore == true
            && ProtectedHeaderText(response).IndexOf("Synthetic ", StringComparison.Ordinal) < 0,
            "Response leaked content or was classified incorrectly.");
        return state;
    }

    private RequestObservation Observe(TestFault fault = TestFault.None)
    {
        var state = new RequestObservation(fault);
        observations.Next = state;
        return state;
    }

    private async Task WithOverride(string sql, object changed, object original, Func<Task> test)
    {
        await using var connection = await admin.OpenConnectionAsync();
        await Pg.Execute(connection, sql, changed, X.Association);
        try { await test(); }
        finally { await Pg.Execute(connection, sql, original, X.Association); }
    }

    private async Task<NpgsqlConnection> OpenSeparate()
    {
        var settings = new NpgsqlConnectionStringBuilder(runtime.ConnectionString) { Pooling = false };
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try { await connection.OpenAsync(); return connection; }
        catch { await connection.DisposeAsync(); throw; }
    }

    private async Task<long> AuditCount() => await Count("SELECT count(*) FROM spike_data.audit_events");
    private async Task<long> ChallengeCount() => await Count("SELECT count(*) FROM spike_data.challenges");

    private async Task<long> Count(string sql)
    {
        await using var connection = await admin.OpenConnectionAsync();
        return await Pg.Value<long>(connection, sql);
    }

    private async Task<SignedRead> FreshProof(NpgsqlConnection connection)
    {
        var challenge = await Pg.Value<Guid>(connection, "SELECT spike_access.open_read()");
        var now = await Pg.Value<long>(connection, "SELECT floor(extract(epoch FROM clock_timestamp()))::bigint");
        return signer.Issue(challenge, X, now + 20);
    }

    private static async Task TryRead(NpgsqlConnection connection, SignedRead proof)
    {
        await using var command = Pg.ReadCommand(connection, proof);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task Denied(Func<Task> action)
    {
        try { await action(); }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InsufficientPrivilege) { return; }
        throw new InvalidOperationException("Expected SQLSTATE 42501.");
    }

    private async Task WaitUntilBlocked(int waiting, int blocker)
    {
        await using var observer = await admin.OpenConnectionAsync();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline)
        {
            if (await Pg.Value<bool>(observer, "SELECT $1=ANY(pg_blocking_pids($2))", default, blocker, waiting)) return;
            await Task.Delay(20);
        }
        throw new InvalidOperationException("Deferred audit did not block commit.");
    }

    private static async Task Cancelled(Task<HttpResponseMessage> pending)
    {
        try { using var response = await pending; }
        catch (OperationCanceledException) { return; }
        throw new InvalidOperationException("The HTTP client unexpectedly obtained a response.");
    }

    private async Task<string> Capture(HttpResponseMessage response)
    {
        var headers = ProtectedHeaderText(response);
        httpMessages.Add(headers);
        var body = await response.Content.ReadAsStringAsync();
        httpMessages.Add(body);
        return body;
    }

    private static string ProtectedHeaderText(HttpResponseMessage response) =>
        response.Headers + "\n" + response.Content.Headers;

    private static HttpRequestMessage NewRequest() => new(HttpMethod.Post, "/inventory");
    private static Task Wait(Task task) => task.WaitAsync(TimeSpan.FromSeconds(8));

    private static void Check(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}

internal sealed class MessageLog : ILoggerProvider
{
    internal ConcurrentQueue<string> Messages { get; } = new();
    public ILogger CreateLogger(string categoryName) => new Collector(Messages);
    public void Dispose() { }

    private sealed class Collector(ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            messages.Enqueue(formatter(state, exception));
            if (exception is not null) messages.Enqueue(exception.ToString());
        }
    }
}
