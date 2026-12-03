using System.Globalization;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal enum RegistrationPhase { BeforeInstallation, BeforeFinalCheck }

internal sealed record RegistrationRaceHooks(string ApplicationName,
    Func<RegistrationPhase, NpgsqlConnection, CancellationToken, Task>? Pause = null,
    bool IncludeErrorDetail = false, int? CommandTimeout = null);

internal static class CreateAndInstallPhysicalAssetRaceTestSupport
{
    internal static Task<NpgsqlConnection> OpenObserverAsync(CreateAndInstallPhysicalAssetTestSupport pilot, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return pilot.OpenObserverAsync();
    }

    internal static async Task<T> ReadAsync<T>(NpgsqlConnection connection, string sql, CancellationToken ct, params object[] args)
    {
        var result = await ScalarAsync(connection, sql, args, ct);
        return Assert.IsType<T>(result);
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, object[] args, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 10 };
        foreach (var arg in args) command.Parameters.AddWithValue(arg);
        return await command.ExecuteScalarAsync(ct);
    }

    internal static async Task<int> WaitForBackendAsync(NpgsqlConnection observer, string applicationName, CancellationToken ct) =>
        (int)await WaitForValueAsync(observer, """
            SELECT pid FROM pg_stat_activity WHERE datname=current_database() AND application_name=$1 AND backend_type='client backend'
            """, ct, applicationName);

    internal static async Task<string> WaitForBlockAsync(NpgsqlConnection observer, int waitingPid, int holdingPid,
        CancellationToken ct, string lockType = "transactionid")
    {
        Assert.NotEqual(waitingPid, holdingPid);
        Assert.NotEqual(observer.ProcessID, waitingPid);
        Assert.NotEqual(observer.ProcessID, holdingPid);
        return (string)await WaitForValueAsync(observer, """
            SELECT format('waiting pid=%s vxid=%s xid=%s (%s), blocker pid=%s vxid=%s xid=%s (%s), lock=%s',
                waiting.pid, w.virtualtransaction, coalesce(waiting.backend_xid::text, 'unassigned'), w.mode,
                holding.pid, h.virtualtransaction, coalesce(holding.backend_xid::text, 'unassigned'), h.mode, w.locktype)
            FROM pg_stat_activity waiting
            JOIN pg_stat_activity holding ON holding.pid=$2 AND holding.datname=waiting.datname
            JOIN pg_locks w ON w.pid=waiting.pid AND NOT w.granted AND w.locktype=$3
            JOIN pg_locks h ON h.pid=holding.pid AND h.granted AND h.locktype=w.locktype
                AND CASE WHEN w.locktype='transactionid' THEN w.transactionid=h.transactionid
                    ELSE ROW(w.database,w.classid,w.objid,w.objsubid)=ROW(h.database,h.classid,h.objid,h.objsubid) END
            WHERE waiting.pid=$1 AND waiting.datname=current_database() AND waiting.wait_event_type='Lock'
                AND pg_blocking_pids(waiting.pid)=ARRAY[holding.pid]
            """, ct, waitingPid, holdingPid, lockType);
    }

    internal static async Task<string?> ObserveBlockWhilePendingAsync(NpgsqlConnection observer, int waitingPid,
        int holdingPid, Task pending, CancellationToken ct)
    {
        using var observation = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var sample = WaitForBlockAsync(observer, waitingPid, holdingPid, observation.Token);
        if (await Task.WhenAny(sample, pending) == pending) await observation.CancelAsync();
        try { return await sample; }
        catch (OperationCanceledException) when (observation.IsCancellationRequested && !ct.IsCancellationRequested) { return null; }
        catch (TimeoutException) when (!ct.IsCancellationRequested) { return null; }
        catch (NpgsqlException ex) when (ex.InnerException is TimeoutException && !ct.IsCancellationRequested) { return null; }
    }

    internal static bool MatchesDeadlockDetail(string? detail, RaceTransaction victim, RaceTransaction holder)
    {
        // PostgreSQL reports its 32-bit transaction IDs here, even when the observer assigned epoch-aware xid8s.
        var lines = detail?.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return lines is { Length: 2 }
            && lines.Contains(DeadlockEdge(victim, holder), StringComparer.Ordinal)
            && lines.Contains(DeadlockEdge(holder, victim), StringComparer.Ordinal);
    }

    private static string DeadlockEdge(RaceTransaction waiting, RaceTransaction holding) => FormattableString.Invariant(
        $"Process {waiting.Pid} waits for ShareLock on transaction {unchecked((uint)holding.Xid)}; blocked by process {holding.Pid}.");

    internal static bool MatchesInstallationHeadContext(string? context, string headTuple)
    {
        var lines = context?.Split('\n', StringSplitOptions.TrimEntries) ?? [];
        return lines.Contains($"while locking tuple {headTuple} in relation \"TerminalLocationHistoryHeads\"", StringComparer.Ordinal)
            && lines.Any(line => line.StartsWith("PL/pgSQL function maintenance.asset_installation_insert_guard() line ", StringComparison.Ordinal))
            && lines.Any(line => line.StartsWith("PL/pgSQL function maintenance.asset_installation_open(", StringComparison.Ordinal));
    }

    internal static async Task<DateTime> WaitPastAsync(NpgsqlConnection observer, DateTime deadline, CancellationToken ct) =>
        (DateTime)await WaitForValueAsync(observer, """
            SELECT observed FROM (SELECT clock_timestamp() AS observed) db_clock WHERE observed >= $1
            """, ct, deadline);

    internal static async Task WaitForBackendExitAsync(NpgsqlConnection observer, int pid, CancellationToken ct) =>
        await WaitForValueAsync(observer, """
            SELECT $1 WHERE NOT EXISTS (SELECT 1 FROM pg_stat_activity WHERE pid=$1)
            """, ct, pid);

    private static async Task<object> WaitForValueAsync(NpgsqlConnection observer, string sql, CancellationToken ct,
        params object[] args)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        try
        {
            do
            {
                if (await ScalarAsync(observer, sql, args, limit.Token) is { } value and not DBNull)
                    return value;
            } while (await tick.WaitForNextTickAsync(limit.Token));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"PostgreSQL did not report the expected state for {string.Join(", ", args)}.");
        }
        throw new InvalidOperationException("The PostgreSQL observation timer ended unexpectedly.");
    }

    internal static async Task<PostgresException> AssertActorFailureAsync(Func<Task> act, string function)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(act);
        Assert.Equal(PostgresErrorCodes.InvalidAuthorizationSpecification, failure.SqlState);
        Assert.Equal("Validated transaction actor required.", failure.MessageText);
        Assert.Contains(function, failure.Where ?? string.Empty, StringComparison.Ordinal);
        return failure;
    }

    internal sealed record RaceTransaction(int Pid, ulong Xid);

    internal sealed class RaceGate(TimeSpan? holdTimeout = null) : IDisposable
    {
        private readonly TaskCompletionSource<RaceTransaction> reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource resume = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal Task<RaceTransaction> Reached => reached.Task;

        internal async Task PauseAsync(NpgsqlConnection connection, CancellationToken ct)
        {
            var xid = await ReadAsync<string>(connection, "SELECT pg_current_xact_id()::text", ct);
            Assert.True(reached.TrySetResult(new(connection.ProcessID, ulong.Parse(xid, CultureInfo.InvariantCulture))));
            await resume.Task.WaitAsync(holdTimeout ?? TimeSpan.FromSeconds(20), ct);
        }

        internal void Release() => resume.TrySetResult();
        public void Dispose() => Release();
    }
}
