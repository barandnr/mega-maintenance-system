using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using Npgsql;

namespace PostgresNativeVerifier;

internal static class HttpsCommitCases
{
    internal const string ProbePath = "/synthetic-c3a3c/commit-a2";
    private static readonly TimeSpan Watchdog = TimeSpan.FromSeconds(12);

    internal static async Task<(int Cases, CommitEvidence Committed)> RunAsync(HttpClient browser, CookieContainer cookies, string token, NpgsqlConnection admin, HttpsCommitResponse probe)
    {
        VerifyPrivileges(admin);
        await ExpectStatusAsync(SendAsync(browser, null), HttpStatusCode.BadRequest);
        await WaitsForBothCommitChecksAsync(browser.BaseAddress!, cookies, token, admin, probe);

        var deferred = await ExpectFailureAsync(browser, token, probe, new(fault: CommitFault.MissingReceipt));
        Checks.Require(deferred.FailureSqlState == PostgresErrorCodes.ForeignKeyViolation && !deferred.CommitReturned,
            "The missing synthetic receipt did not fail the real deferred COMMIT.");
        VerifyDatabaseState(admin, Expected(deferred), "aborted", hasPair: false);

        var rollback = await ExpectFailureAsync(browser, token, probe, new(fault: CommitFault.AbortedTransaction));
        Checks.Require(rollback.CommitReturned && rollback.ObserverAttempted && !rollback.ObserverConfirmed,
            "The independent observer did not reject the normal return on an aborted transaction.");
        VerifyDatabaseState(admin, Expected(rollback), "aborted", hasPair: false);

        var lost = await ExpectFailureAsync(browser, token, probe, new(fault: CommitFault.LostAcknowledgement));
        Checks.Require(!lost.CommitReturned && !lost.ObserverAttempted, "Lost acknowledgement unexpectedly reached the observer.");
        VerifyDatabaseState(admin, Expected(lost), "committed", hasPair: true);

        var wrong = await ExpectFailureAsync(browser, token, probe, new(fault: CommitFault.WrongCorrelation));
        Checks.Require(wrong.CommitReturned && wrong.ObserverAttempted && !wrong.ObserverConfirmed,
            "The observer did not reject a mismatched correlation.");
        VerifyDatabaseState(admin, Expected(wrong), "committed", hasPair: true);

        var oversized = await ExpectFailureAsync(browser, token, probe, new(HttpsCommitResponse.MaximumBytes + 1));
        Checks.Require(oversized.Evidence is null && !oversized.CommitReturned && !oversized.ObserverAttempted,
            "An oversized response reached staging or acknowledgement.");

        var timedOut = await ExpectFailureAsync(browser, token, probe, new()
        {
            BeforeObserve = cancellation => Task.Delay(Timeout.InfiniteTimeSpan, cancellation)
        });
        Checks.Require(timedOut.CommitReturned && !timedOut.ObserverAttempted, "An expired request continued to confirmation.");
        VerifyDatabaseState(admin, Expected(timedOut), "committed", hasPair: true);

        await DisconnectRollsBackAsync(browser, token, admin, probe);

        var fresh = new CommitRequest();
        probe.Arm(fresh);
        using (var response = await SendAsync(browser, token))
            await ExpectSuccessAsync(response, fresh.Length);
        Checks.Require(fresh.ObserverConfirmed && Expected(fresh).Xid != Expected(lost).Xid
            && Expected(fresh).Correlation != Expected(lost).Correlation,
            "Recovery did not use a fresh transaction and correlation.");
        VerifyDatabaseState(admin, Expected(fresh), "committed", hasPair: true);

        var fenced = await ExpectFailureAsync(browser, token, probe, new() { BeforePublish = probe.CloseFence });
        Checks.Require(fenced.ObserverConfirmed, "Fence test did not reach the confirmed publication decision.");
        VerifyDatabaseState(admin, Expected(fenced), "committed", hasPair: true);
        var closed = await ExpectFailureAsync(browser, token, probe, new());
        Checks.Require(closed.Evidence is null, "A closed local fence admitted another transaction.");
        return (12, Expected(fresh));
    }

    internal static async Task VerifyObserverFenceAsync(VerifierFixture fixture, HttpsCommitResponse probe, CommitEvidence evidence)
    {
        using var watchdog = new CancellationTokenSource(Watchdog);
        var cancellation = watchdog.Token;
        Checks.Require(await probe.ConfirmAsync(evidence, cancellation), "The committed pair did not match before closing the DB fence.");

        CommitEvidence[] mismatches =
        [
            evidence with { Audience = Guid.NewGuid() },
            evidence with { Epoch = Guid.NewGuid() },
            evidence with { BackendPid = 0 },
            evidence with { Length = evidence.Length + 1 }
        ];
        foreach (var mismatch in mismatches)
            Checks.Require(!await probe.ConfirmAsync(mismatch, cancellation), "The observer accepted a mismatched evidence field.");

        Checks.Require(fixture.Fence(), "Could not close the isolated database publication fence.");
        Checks.Require(!await probe.ConfirmAsync(evidence, cancellation), "The observer accepted a committed pair after the DB fence closed.");
    }

    private static async Task WaitsForBothCommitChecksAsync(Uri address, CookieContainer cookies, string token, NpgsqlConnection admin,
        HttpsCommitResponse probe)
    {
        var atCommit = Signal();
        var resumeCommit = Signal();
        var atObserver = Signal();
        var resumeObserver = Signal();
        var request = new CommitRequest(HttpsCommitResponse.MaximumBytes)
        {
            BeforeCommit = cancellation => PauseAsync(atCommit, resumeCommit, cancellation),
            BeforeObserve = cancellation => PauseAsync(atObserver, resumeObserver, cancellation)
        };
        probe.Arm(request);
        using var watchdog = new CancellationTokenSource(Watchdog);
        using var client = new TcpClient(AddressFamily.InterNetwork);
        await client.ConnectAsync(IPAddress.Loopback, address.Port, watchdog.Token);
        await using var tls = new SslStream(client.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = address.IdnHost }, watchdog.Token);
        var cookie = cookies.GetCookieHeader(new Uri(address, ProbePath));
        await tls.WriteAsync(Encoding.ASCII.GetBytes(
            $"POST {ProbePath} HTTP/1.1\r\nHost: {address.Authority}\r\nCookie: {cookie}\r\nX-CSRF-TOKEN: {token}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), watchdog.Token);
        var responseBytes = new byte[HttpsCommitResponse.MaximumBytes + 4096];
        var firstByte = tls.ReadAsync(responseBytes.AsMemory(0, 1), watchdog.Token).AsTask();
        try
        {
            await atCommit.Task.WaitAsync(Watchdog);
            VerifyDatabaseState(admin, Expected(request), "in progress", hasPair: false);
            await RequireNoBytesAsync(firstByte, "before PostgreSQL COMMIT");
            resumeCommit.TrySetResult();

            await atObserver.Task.WaitAsync(Watchdog);
            Checks.Require(request.CommitReturned, "Observer barrier was reached before normal commit return.");
            VerifyDatabaseState(admin, Expected(request), "committed", hasPair: true);
            await RequireNoBytesAsync(firstByte, "before the independent observer");
            resumeObserver.TrySetResult();

            Checks.Require(await firstByte == 1, "The TLS connection ended before a response arrived.");
            var count = 1;
            while (count < responseBytes.Length)
            {
                var read = await tls.ReadAsync(responseBytes.AsMemory(count), watchdog.Token);
                if (read == 0)
                    break;
                count += read;
            }
            VerifyWireResponse(responseBytes.AsSpan(0, count), request.Length);
            Checks.Require(request.ObserverConfirmed, "HTTPS success was not backed by independent confirmation.");
        }
        finally
        {
            resumeCommit.TrySetResult();
            resumeObserver.TrySetResult();
        }
    }

    private static async Task DisconnectRollsBackAsync(HttpClient browser, string token, NpgsqlConnection admin, HttpsCommitResponse probe)
    {
        var atCommit = Signal();
        using var disconnect = new CancellationTokenSource();
        var request = new CommitRequest
        {
            BeforeCommit = cancellation => PauseAsync(atCommit, Signal(), cancellation)
        };
        probe.Arm(request);
        var pending = SendAsync(browser, token, disconnect.Token);
        await atCommit.Task.WaitAsync(Watchdog);
        await RequireNoBytesAsync(pending, "before the client disconnect");
        await disconnect.CancelAsync();
        try
        {
            using var response = await pending.WaitAsync(Watchdog);
            throw new TestFailure("The disconnected client received an HTTP response.");
        }
        catch (OperationCanceledException) when (disconnect.IsCancellationRequested)
        {
            await request.Finished.Task.WaitAsync(Watchdog);
        }

        Checks.Require(request.ClientAborted, "Kestrel did not observe the client disconnect.");
        Checks.Require(!request.CommitReturned && !request.ObserverAttempted, "The disconnected request passed the commit gate.");
        VerifyDatabaseState(admin, Expected(request), "aborted", hasPair: false);
    }

    private static async Task<CommitRequest> ExpectFailureAsync(HttpClient browser, string token, HttpsCommitResponse probe,
        CommitRequest request)
    {
        probe.Arm(request);
        await ExpectStatusAsync(SendAsync(browser, token), HttpStatusCode.ServiceUnavailable);
        return request;
    }

    private static async Task ExpectStatusAsync(Task<HttpResponseMessage> pending, HttpStatusCode status)
    {
        using var response = await pending.WaitAsync(Watchdog);
        Checks.Require(response.StatusCode == status && response.Headers.CacheControl?.NoStore == true
            && response.Content.Headers.ContentType is null && (await response.Content.ReadAsByteArrayAsync()).Length == 0,
            $"Expected bodyless non-cacheable HTTP {(int)status}, received {(int)response.StatusCode}.");
    }

    private static async Task ExpectSuccessAsync(HttpResponseMessage response, int length)
    {
        Checks.Require(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore == true
            && response.Content.Headers.ContentType?.MediaType == "application/octet-stream"
            && response.Content.Headers.ContentLength == length, $"Unexpected commit-gated response HTTP {(int)response.StatusCode}.");
        var body = await response.Content.ReadAsByteArrayAsync();
        Checks.Require(body.Length == length && body.All(value => value == HttpsCommitResponse.SyntheticByte),
            "The committed response did not contain the exact bounded synthetic result.");
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient browser, string? token, CancellationToken cancellation = default)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ProbePath);
        if (token is not null)
            message.Headers.Add("X-CSRF-TOKEN", token);
        return await browser.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellation);
    }

    private static CommitEvidence Expected(CommitRequest request) =>
        request.Evidence ?? throw new TestFailure("The stage did not report synthetic commit evidence.");

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static Task PauseAsync(TaskCompletionSource arrived, TaskCompletionSource resume, CancellationToken cancellation)
    {
        arrived.TrySetResult();
        return resume.Task.WaitAsync(cancellation);
    }

    private static async Task RequireNoBytesAsync(Task pending, string phase)
    {
        var earliest = await Task.WhenAny(pending, Task.Delay(TimeSpan.FromMilliseconds(150)));
        Checks.Require(earliest != pending, $"HTTPS response data became available {phase}.");
    }

    private static void VerifyWireResponse(ReadOnlySpan<byte> response, int length)
    {
        var headerEnd = response.IndexOf("\r\n\r\n"u8);
        Checks.Require(headerEnd >= 0, "Expected HTTP/1.1 headers after both commit checks.");
        var headers = Encoding.ASCII.GetString(response[..headerEnd]);
        Checks.Require(headers.StartsWith("HTTP/1.1 200 ", StringComparison.Ordinal)
            && headers.Contains($"\r\nContent-Length: {length}", StringComparison.OrdinalIgnoreCase)
            && headers.Contains("\r\nContent-Type: application/octet-stream", StringComparison.OrdinalIgnoreCase)
            && headers.Contains("\r\nCache-Control: no-store", StringComparison.OrdinalIgnoreCase),
            "Expected a successful and non-cacheable raw HTTPS response.");
        var body = response[(headerEnd + 4)..];
        Checks.Require(body.Length == length && body.IndexOfAnyExcept(HttpsCommitResponse.SyntheticByte) < 0,
            "The raw HTTPS response did not contain the exact bounded synthetic result.");
    }

    private static void VerifyDatabaseState(NpgsqlConnection admin, CommitEvidence expected, string status, bool hasPair)
    {
        using var command = VerifierFixture.Command(admin, """
            SELECT pg_catalog.pg_xact_status($1::text::xid8),
                EXISTS (SELECT 1 FROM c3a3c_api.parent WHERE correlation = $2),
                EXISTS (SELECT 1 FROM c3a3c_api.receipt WHERE correlation = $2)
            """, null, expected.Xid, expected.Correlation);
        using var row = command.ExecuteReader();
        Checks.Require(row.Read() && row.GetString(0) == status && row.GetBoolean(1) == hasPair && row.GetBoolean(2) == hasPair,
            $"The independent test connection did not see the expected {status} transaction and exact evidence presence.");
    }

    private static void VerifyPrivileges(NpgsqlConnection admin) =>
        Checks.Require(Equals(true, VerifierFixture.Scalar(admin, """
            SELECT has_function_privilege('c3a2b_executor', 'c3a3c_api.stage_result(bytea,bytea,uuid,integer,boolean)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_observer', 'c3a3c_api.stage_result(bytea,bytea,uuid,integer,boolean)', 'EXECUTE')
                AND has_function_privilege('c3a2b_observer', 'c3a3c_api.confirm_result(uuid,text,integer,uuid,uuid,integer)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_executor', 'c3a3c_api.confirm_result(uuid,text,integer,uuid,uuid,integer)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_general', 'c3a3c_api.confirm_result(uuid,text,integer,uuid,uuid,integer)', 'EXECUTE')
                AND NOT has_function_privilege('c3a2b_history', 'c3a3c_api.stage_result(bytea,bytea,uuid,integer,boolean)', 'EXECUTE')
                AND NOT has_table_privilege('c3a2b_executor', 'c3a3c_api.parent', 'SELECT,INSERT,UPDATE,DELETE')
                AND NOT has_table_privilege('c3a2b_observer', 'c3a3c_api.parent', 'SELECT,INSERT,UPDATE,DELETE')
                AND NOT has_table_privilege('c3a2b_executor', 'c3a3c_api.receipt', 'SELECT,INSERT,UPDATE,DELETE')
                AND NOT has_table_privilege('c3a2b_observer', 'c3a3c_api.receipt', 'SELECT,INSERT,UPDATE,DELETE')
            """)), "Commit evidence privileged interfaces are not isolated.");
}
