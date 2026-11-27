using System.Globalization;
using Npgsql;

namespace PostgresHmacFeasibility;

internal static class TransactionMetadataTests
{
    internal static int Run(NpgsqlConnection connection, NpgsqlConnectionStringBuilder target)
    {
        var cases = CheckTransactions(connection, target);
        cases += CheckPool(target);
        cases += CheckCancellation(connection);
        return cases;
    }

    private static int CheckTransactions(NpgsqlConnection connection, NpgsqlConnectionStringBuilder target)
    {
        Program.Execute(connection, "CREATE TEMP SEQUENCE c3a2a_nonce_probe CACHE 1 NO CYCLE");
        using var first = connection.BeginTransaction();
        var initial = ReadIdentity(connection, first);
        first.Save("before_probe");
        var firstValue = ReadProbe(connection, first);
        first.Rollback("before_probe");
        Checks.Require(ReadIdentity(connection, first) == initial, "Savepoint changed top-level transaction identity.");
        Checks.Require(ReadProbe(connection, first) > firstValue, "Synthetic sequence value recycled after savepoint rollback.");

        using (var separate = Program.Open(target))
        using (var other = separate.BeginTransaction())
        {
            var differentBackend = ReadIdentity(separate, other);
            Checks.Require(differentBackend.Pid != initial.Pid && differentBackend.Xid != initial.Xid,
                "Separate connection did not produce distinct backend and xid.");
        }

        first.Rollback();
        using var next = connection.BeginTransaction();
        var differentTransaction = ReadIdentity(connection, next);
        Checks.Require(differentTransaction.Pid == initial.Pid && differentTransaction.Xid != initial.Xid,
            "New transaction on same backend did not change the xid.");
        return 4;
    }

    private static int CheckPool(NpgsqlConnectionStringBuilder target)
    {
        // Pooling is enabled only for this isolated metadata probe. No keys are used on these leases.
        var poolTarget = new NpgsqlConnectionStringBuilder(target.ConnectionString)
        {
            Pooling = true,
            MaxPoolSize = 1,
            Multiplexing = false,
            NoResetOnClose = false
        };
        using var pool = NpgsqlDataSource.Create(poolTarget.ConnectionString);
        (int Pid, ulong Xid) first;
        using (var connection = pool.OpenConnection())
        using (var transaction = connection.BeginTransaction())
            first = ReadIdentity(connection, transaction);
        using var reused = pool.OpenConnection();
        using var next = reused.BeginTransaction();
        var second = ReadIdentity(reused, next);
        Checks.Require(first.Pid == second.Pid && first.Xid != second.Xid,
            "Pool probe did not reuse a physical backend with a new top-level xid.");
        return 1;
    }

    private static int CheckCancellation(NpgsqlConnection connection)
    {
        using (var transaction = connection.BeginTransaction())
        {
            Program.Execute(connection, "SET LOCAL statement_timeout = '150ms'", transaction);
            ExpectSqlState(() => Program.Execute(connection, "SELECT pg_catalog.pg_sleep(2)", transaction),
                PostgresErrorCodes.QueryCanceled, "Server-side timeout was not observed.");
            ExpectSqlState(() => _ = ReadIdentity(connection, transaction),
                PostgresErrorCodes.InFailedSqlTransaction, "Timed-out transaction continued to accept commands.");
            transaction.Rollback();
        }

        using var next = connection.BeginTransaction();
        using var command = new NpgsqlCommand("SELECT pg_catalog.pg_sleep(3)", connection, next);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        try
        {
            command.ExecuteNonQueryAsync(cancellation.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            ExpectSqlState(() => _ = ReadIdentity(connection, next),
                PostgresErrorCodes.InFailedSqlTransaction, "Client cancellation did not abort the server transaction.");
            next.Rollback();
            return 4;
        }
        throw new TestFailure("Client cancellation was not observed.");
    }

    private static void ExpectSqlState(Action action, string sqlState, string label)
    {
        try
        {
            action();
        }
        catch (PostgresException error) when (error.SqlState == sqlState)
        {
            return;
        }
        throw new TestFailure(label);
    }

    private static (int Pid, ulong Xid) ReadIdentity(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        using var command = new NpgsqlCommand("""
            SELECT pg_catalog.pg_backend_pid(), pg_catalog.pg_current_xact_id()::text
            """, connection, transaction);
        using var result = command.ExecuteReader();
        Checks.Require(result.Read(), "Missing PostgreSQL transaction identity.");
        return (result.GetInt32(0), ulong.Parse(result.GetString(1), CultureInfo.InvariantCulture));
    }

    private static long ReadProbe(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        using var command = new NpgsqlCommand("SELECT pg_catalog.nextval('pg_temp.c3a2a_nonce_probe')", connection, transaction);
        return (long)(command.ExecuteScalar() ?? throw new TestFailure("Missing synthetic sequence value."));
    }
}
