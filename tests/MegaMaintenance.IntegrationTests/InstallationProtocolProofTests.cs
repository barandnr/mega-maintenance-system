using System.Data;
using Npgsql;
using Xunit.Abstractions;

namespace MegaMaintenance.IntegrationTests;

// Deliberately runs on the five pre-B2.6 migrations, before any installation implementation.
[Collection("Identity database")]
public sealed class InstallationProtocolProofTests(IdentityDatabaseFixture database, ITestOutputHelper output)
{
    private const string ProtocolSql = """
        CREATE SCHEMA installation_proof;
        CREATE FUNCTION installation_proof.mark(p_position uuid, p_installation boolean) RETURNS void
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $body$
        DECLARE own_namespace integer; opposite_namespace oid; position_key integer;
        BEGIN
            own_namespace := CASE WHEN p_installation THEN 1602602 ELSE 1602601 END;
            opposite_namespace := CASE WHEN p_installation THEN 1602601 ELSE 1602602 END;
            position_key := pg_catalog.hashtext(p_position::text);
            IF EXISTS(SELECT 1 FROM pg_catalog.pg_locks
                WHERE locktype='advisory' AND pid=pg_catalog.pg_backend_pid()
                  AND database=(SELECT oid FROM pg_catalog.pg_database WHERE datname=pg_catalog.current_database())
                  AND classid=opposite_namespace AND objid=(position_key::bigint & 4294967295)::oid
                  AND objsubid=2 AND granted AND mode IN ('ShareLock','ExclusiveLock')) THEN
                RAISE EXCEPTION 'Position revision and installation cannot share a transaction.' USING ERRCODE='25000';
            END IF;
            PERFORM pg_catalog.pg_advisory_xact_lock_shared(own_namespace,position_key);
        END;
        $body$;
        CREATE FUNCTION installation_proof.revision_guard() RETURNS trigger
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $body$
        BEGIN
            PERFORM installation_proof.mark(NEW."PositionId",false);
            RETURN NEW;
        END;
        $body$;
        CREATE TRIGGER functional_position_aa_proof BEFORE INSERT ON maintenance."FunctionalPositionRevisions"
            FOR EACH ROW EXECUTE FUNCTION installation_proof.revision_guard();
        CREATE FUNCTION installation_proof.install(p_position uuid) RETURNS bigint
        LANGUAGE plpgsql VOLATILE SECURITY INVOKER SET search_path=pg_catalog,pg_temp AS $body$
        DECLARE revision bigint;
        BEGIN
            IF pg_catalog.current_setting('transaction_isolation') <> 'read committed' THEN
                RAISE EXCEPTION 'Installation requires READ COMMITTED.' USING ERRCODE='25000';
            END IF;
            PERFORM installation_proof.mark(p_position,true);
            PERFORM 1 FROM maintenance."FunctionalPositions" WHERE "Id"=p_position FOR SHARE;
            SELECT max("RevisionNumber") INTO STRICT revision FROM maintenance."FunctionalPositionRevisions" WHERE "PositionId"=p_position;
            RETURN revision;
        END;
        $body$;
        """;

    private async Task<PositionTestStore> CreateAsync()
    {
        var store = await PositionTestStore.CreateAsync(database.ConnectionString, isolated: true, migration: PositionTestStore.Migration);
        await using var connection = await store.OpenAsync();
        await HistoryTestSupport.ExecuteAsync(connection, ProtocolSql);
        return store;
    }

    [Theory]
    [InlineData(IsolationLevel.ReadCommitted, true)]
    [InlineData(IsolationLevel.Serializable, false)]
    [InlineData(IsolationLevel.RepeatableRead, false)]
    public async Task InstallationIsolationIsEnforced(IsolationLevel isolation, bool permitted)
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(isolation);
        await using var command = Install(connection, id);
        if (permitted) Assert.Equal(1L, await command.ExecuteScalarAsync());
        else Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync())).SqlState);
        output.WriteLine($"Proof A installation {isolation}: {(permitted ? "accepted" : "25000")}");
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task LocationAndInstallationCannotBeCombined(bool locationFirst, bool savepoint)
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(locationFirst ? IsolationLevel.Serializable : IsolationLevel.ReadCommitted);
        var location = $"""INSERT INTO maintenance."Locations"("Id","TerminalId","DisplayName","CreatedAtUtc") VALUES('{Guid.NewGuid()}','{store.TerminalId}','Synthetic proof',clock_timestamp())""";
        if (savepoint) await transaction.SaveAsync("before_operations");
        if (locationFirst)
        {
            await HistoryTestSupport.ExecuteAsync(connection, location);
            await using var command = Install(connection, id);
            Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync())).SqlState);
        }
        else
        {
            await using var command = Install(connection, id);
            await command.ExecuteScalarAsync();
            Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, location))).SqlState);
        }
        if (savepoint) await transaction.RollbackAsync("before_operations");
        await transaction.RollbackAsync();
        output.WriteLine($"Proof A mixed Location/Installation locationFirst={locationFirst}, savepoint={savepoint}: 25000");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostQueryIsolationChangeIsRejected(bool savepoint)
    {
        await using var store = await CreateAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT 1");
        if (savepoint) await transaction.SaveAsync("after_query");
        var error = await Assert.ThrowsAsync<PostgresException>(() => HistoryTestSupport.ExecuteAsync(connection, "SET TRANSACTION ISOLATION LEVEL SERIALIZABLE"));
        Assert.Equal("25001", error.SqlState);
        output.WriteLine($"Proof A isolation switch after query, savepoint={savepoint}: {error.SqlState}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SharedHeaderLockSelectsCommittedRevisionAfterWaiting(bool installationFirst)
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync("old");
        await using var left = await store.OpenAsync();
        await using var right = await store.OpenAsync();
        await using var a = await left.BeginTransactionAsync();
        await using var b = await right.BeginTransactionAsync();
        await using var install = Install(left, id);
        await using var revision = store.Revision(right, id, 2, 1, tag: "new");
        if (installationFirst)
        {
            Assert.Equal(1L, await install.ExecuteScalarAsync());
            var pending = revision.ExecuteNonQueryAsync();
            await WaitForLockAsync(store.ConnectionString, right.ProcessID);
            Assert.False(pending.IsCompleted);
            await a.CommitAsync();
            await pending;
            await b.CommitAsync();
        }
        else
        {
            await revision.ExecuteNonQueryAsync();
            var pending = install.ExecuteScalarAsync();
            await WaitForLockAsync(store.ConnectionString, left.ProcessID);
            Assert.False(pending.IsCompleted);
            await b.CommitAsync();
            Assert.Equal(2L, await pending);
            await a.CommitAsync();
        }
        output.WriteLine($"Proof B installationFirst={installationFirst}: actual lock wait, selected revision {(installationFirst ? 1 : 2)}");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TriggerMarkersRejectBothOrdersDespiteGucAndUnlock(bool installationFirst)
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var install = Install(connection, id);
        await using var revision = store.Revision(connection, id, 2, 1);
        if (installationFirst) await install.ExecuteScalarAsync();
        else await revision.ExecuteNonQueryAsync();
        await HistoryTestSupport.ExecuteAsync(connection, $"""
            SET LOCAL app.installation_writer='false';
            SELECT pg_advisory_unlock_all();
            SELECT pg_advisory_unlock(1602601,hashtext('{id}'));
            SELECT pg_advisory_unlock_shared(1602602,hashtext('{id}'));
            """);
        var error = installationFirst
            ? await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())
            : await Assert.ThrowsAsync<PostgresException>(() => install.ExecuteScalarAsync());
        Assert.Equal("25000", error.SqlState);
        output.WriteLine($"Proof C installationFirst={installationFirst}: real trigger marker survives GUC/session unlocks, 25000");
    }

    [Fact]
    public async Task SavepointRollbackClearsOnlyRolledBackMarkers()
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await transaction.SaveAsync("revision");
        await using var revision = store.Revision(connection, id, 2, 1);
        await revision.ExecuteNonQueryAsync();
        await transaction.RollbackAsync("revision");
        await using var install = Install(connection, id);
        Assert.Equal(1L, await install.ExecuteScalarAsync());
        await transaction.SaveAsync("after_installation");
        await transaction.RollbackAsync("after_installation");
        Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())).SqlState);
        output.WriteLine("Proof C savepoint rollback clears reverted revision marker and preserves prior installation marker.");
    }

    [Fact]
    public async Task ForgedLocksCanDenyButCannotAuthorizeOrLeakAcrossBackends()
    {
        await using var store = await CreateAsync();
        var id = await store.InsertAsync();
        await using var connection = await store.OpenAsync();
        await using var other = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        // Same key in bigint namespace, and a real revision marker on another backend, do not match.
        await HistoryTestSupport.ExecuteAsync(connection, $"SELECT pg_advisory_lock((1602601::bigint<<32) | (hashtext('{id}')::bigint & 4294967295))");
        await HistoryTestSupport.ExecuteAsync(other, $"SELECT pg_advisory_lock_shared(1602601,hashtext('{id}'))");
        await using var install = Install(connection, id);
        Assert.Equal(1L, await install.ExecuteScalarAsync());
        await using var revision = store.Revision(connection, id, 2, 1);
        Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => revision.ExecuteNonQueryAsync())).SqlState);
        await transaction.RollbackAsync();
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT pg_advisory_unlock_all()");
        await HistoryTestSupport.ExecuteAsync(other, "SELECT pg_advisory_unlock_all()");
        await HistoryTestSupport.ExecuteAsync(connection, $"SELECT pg_advisory_lock_shared(1602601,hashtext('{id}'))");
        Assert.Equal("25000", (await Assert.ThrowsAsync<PostgresException>(() => install.ExecuteScalarAsync())).SqlState);
        await HistoryTestSupport.ExecuteAsync(connection, "SELECT pg_advisory_unlock_all()");
        output.WriteLine("Proof C backend/database/two-int namespace scoped. Forged session marker only denies. Shared markers never grant permission.");
    }

    internal static async Task WaitForLockAsync(string connectionString, int pid)
    {
        await using var observer = new NpgsqlConnection(connectionString);
        await observer.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT wait_event_type='Lock' FROM pg_stat_activity WHERE pid=@pid", observer);
        command.Parameters.AddWithValue("pid", pid);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!Equals(await command.ExecuteScalarAsync(deadline.Token), true)) await Task.Delay(25, deadline.Token);
    }

    private static NpgsqlCommand Install(NpgsqlConnection connection, Guid id)
    {
        var command = new NpgsqlCommand("SELECT installation_proof.install(@position)", connection);
        command.Parameters.AddWithValue("position", id);
        return command;
    }
}
