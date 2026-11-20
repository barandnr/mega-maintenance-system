#:package Npgsql@10.0.3

using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Npgsql;

return await Spike.RunAsync(args);

internal sealed record ReadRequest(Guid Challenge, Guid Account, Guid Session, Guid Association,
    string Operation, string Projection, long Expires, byte[] Signature);

internal sealed class Spike(string adminConnection, string runtimePassword, byte[] key)
{
    private static readonly Guid AccountX = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private static readonly Guid AccountY = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private static readonly Guid SessionX = Guid.Parse("20000000-0000-0000-0000-000000000001");
    private static readonly Guid SessionY = Guid.Parse("20000000-0000-0000-0000-000000000002");
    private static readonly Guid AssociationX = Guid.Parse("30000000-0000-0000-0000-000000000001");
    private static readonly Guid AssociationY = Guid.Parse("30000000-0000-0000-0000-000000000002");
    private const string Operation = "customer.inventory.read";
    private const string Projection = "current-minimum";
    private const string ReadSql = "SELECT * FROM spike_access.read_current($1,$2,$3,$4,$5,$6,$7,$8)";
    private int passed;
    private int failed;

    internal static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var isolation = Environment.GetEnvironmentVariable("MEGA_C1_C1A_ISOLATION");
            if (!Guid.TryParseExact(isolation, "N", out _)
                || args.Length != 1
                || Environment.GetEnvironmentVariable("MEGA_C1_C1A_ADMIN") is not { Length: > 0 } admin)
                throw new InvalidOperationException("Use the isolated PostgreSQL runner.");
            var settings = new NpgsqlConnectionStringBuilder(admin);
            if (settings.Host != "127.0.0.1" || settings.Database != "mega_c1_c1a_spike_tests"
                || settings.Username != "spike_test_admin" || settings.Port < 1024 || settings.Pooling)
                throw new InvalidOperationException("Unexpected spike database or principal.");
            using var key = new Secret();
            var runtimePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var spike = new Spike(settings.ConnectionString, runtimePassword, key.Bytes);
            await using var connection = await spike.Admin();
            var marker = await Value<string>(connection, """
                SELECT shobj_description(oid, 'pg_database') FROM pg_database WHERE datname = current_database()
                """);
            Check(marker == "synthetic-c1-c1a-" + isolation, "Isolated database marker mismatch.");
            var version = await Value<string>(connection, "SHOW server_version_num");
            Check(version.StartsWith("18", StringComparison.Ordinal), "PostgreSQL 18 is required.");
            Console.WriteLine("PostgreSQL: " + await Value<string>(connection, "SELECT version()"));

            await using (var setup = await connection.BeginTransactionAsync())
            {
                await Execute(connection, await File.ReadAllTextAsync(args[0]));
                await Execute(connection, "INSERT INTO spike_data.verifier_key (id, secret) VALUES (1,$1)", key.Bytes);
                // Test-created hexadecimal bytes are the only interpolated value.
                await Execute(connection, $"ALTER ROLE spike_runtime PASSWORD '{runtimePassword}'");
                await setup.CommitAsync();
            }

            await spike.Test("runtime ACL and owner separation", spike.Permissions);
            await spike.Test("FOR SHARE needs UPDATE, guarded lock grant", spike.MinimumLock);
            await spike.Test("shared terminal exact scope and allowlisted projection", spike.Isolation);
            await spike.Test("missing, wrong and mismatched account/session", spike.AccountSession);
            await spike.Test("operation, projection, scope and unsigned input", spike.Binding);
            await spike.Test("same-transaction reuse and cross-transaction replay", spike.Replay);
            await spike.Test("definer search_path overrides caller setting", spike.SearchPath);
            await spike.Test("read locks first, revoke waits until commit", spike.ReadFirst);
            await spike.Test("revoke locks first, waiting read sees committed revoke", spike.RevokeFirst);
            await spike.Test("audit error rolls back and suppresses application reply", spike.ImmediateAudit);
            await spike.Test("deferred audit error at commit suppresses application reply", spike.DeferredAudit);
            Console.WriteLine($"Spike total: {spike.passed} passed, {spike.failed} failed.");
            return spike.failed == 0 ? 0 : 1;
        }
        catch (PostgresException error)
        {
            Console.Error.WriteLine($"Spike setup failed: SQLSTATE {error.SqlState} ({error.MessageText}).");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"Spike setup failed: {error.GetType().Name} ({error.Message}).");
            return 1;
        }
    }

    private async Task Test(string name, Func<Task> test)
    {
        try
        {
            await test();
            passed++;
            Console.WriteLine("PASS " + name);
        }
        catch (Exception error)
        {
            failed++;
            Console.WriteLine($"FAIL {name}: {error.GetType().Name} ({error.Message})");
        }
    }

    private async Task<NpgsqlConnection> Admin() => await Open(adminConnection);

    private async Task<NpgsqlConnection> Runtime()
    {
        var settings = new NpgsqlConnectionStringBuilder(adminConnection) { Username = "spike_runtime", Password = runtimePassword };
        return await Open(settings.ConnectionString);
    }

    private static async Task<NpgsqlConnection> Open(string connectionString)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync();
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private async Task Permissions()
    {
        await using var admin = await Admin();
        Check(await Value<bool>(admin, """
            SELECT count(*) = 4 AND bool_and(NOT rolcanlogin AND NOT rolsuper AND NOT rolinherit
                AND NOT rolcreaterole AND NOT rolcreatedb AND NOT rolbypassrls AND NOT rolreplication)
            FROM pg_roles WHERE rolname IN ('spike_state_owner','spike_read_owner','spike_audit_owner','spike_reader_without_lock')
            """), "An expected restricted owner is absent or has excessive role attributes.");
        Check(await Value<bool>(admin, """
            SELECT NOT EXISTS (
                SELECT 1 FROM pg_roles r WHERE r.rolname LIKE 'spike_%' AND r.rolname <> 'spike_runtime'
                AND pg_has_role('spike_runtime', r.oid, 'MEMBER'))
            AND NOT EXISTS (SELECT 1 FROM pg_auth_members m JOIN pg_roles r ON r.oid=m.member
                WHERE r.rolname='spike_runtime')
            """), "Runtime inherits or can assume another role.");
        Check(await Value<bool>(admin, """
            SELECT count(*) = 2 AND bool_and(p.prosecdef
                AND p.proconfig @> ARRAY['search_path=pg_catalog, pg_temp']
                AND NOT EXISTS (SELECT 1 FROM aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                    WHERE a.grantee=0 AND a.privilege_type='EXECUTE')
                AND has_function_privilege('spike_runtime',p.oid,'EXECUTE'))
            FROM pg_proc p JOIN pg_namespace n ON n.oid=p.pronamespace WHERE n.nspname='spike_access'
            """), "Public facade function ACL or search_path mismatch.");
        Check(await Value<bool>(admin, """
            SELECT pg_get_userbyid(p.proowner)='spike_state_owner' FROM pg_proc p
            WHERE p.oid='spike_access.open_read()'::regprocedure
            """), "Challenge owner mismatch.");
        Check(await Value<bool>(admin, """
            SELECT pg_get_userbyid(p.proowner)='spike_read_owner' FROM pg_proc p
            WHERE p.oid='spike_access.read_current(uuid,uuid,uuid,uuid,text,text,bigint,bytea)'::regprocedure
            """), "Projection owner mismatch.");
        Check(await Value<bool>(admin, """
            SELECT pg_get_userbyid(p.proowner)='spike_audit_owner' FROM pg_proc p
            WHERE p.oid='spike_private.append_read(uuid,uuid,bigint)'::regprocedure
            """), "Audit owner mismatch.");
        Check(await Value<bool>(admin, """
            SELECT NOT has_schema_privilege('spike_runtime','spike_access','CREATE')
                AND NOT has_schema_privilege('spike_runtime','public','CREATE')
                AND NOT has_database_privilege('spike_runtime',current_database(),'TEMPORARY')
                AND NOT has_schema_privilege('spike_runtime','spike_private','USAGE')
                AND NOT has_schema_privilege('spike_runtime','spike_data','USAGE')
                AND NOT has_schema_privilege('spike_runtime','spike_crypto','USAGE')
                AND NOT has_function_privilege('spike_runtime','spike_private.append_read(uuid,uuid,bigint)','EXECUTE')
                AND NOT has_function_privilege('spike_runtime','spike_private.consume(uuid,uuid,uuid,uuid,text,text,bigint,bytea)','EXECUTE')
                AND NOT EXISTS (
                    SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                    WHERE c.relkind='r' AND n.nspname='spike_data'
                    AND (has_table_privilege('spike_runtime',c.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                        OR has_any_column_privilege('spike_runtime',c.oid,'SELECT,INSERT,UPDATE,REFERENCES')))
            """), "Runtime acquired internal object privileges.");
        Check(await Value<bool>(admin, """
            SELECT NOT has_column_privilege('spike_read_owner','spike_data.verifier_key','secret','SELECT')
                AND NOT has_column_privilege('spike_read_owner','spike_data.assets','private_label','SELECT')
                AND NOT has_column_privilege('spike_state_owner','spike_data.assets','display_name','SELECT')
                AND NOT has_column_privilege('spike_audit_owner','spike_data.assets','display_name','SELECT')
                AND NOT has_any_column_privilege('spike_read_owner','spike_data.audit_events','SELECT,INSERT,UPDATE')
            """), "Definer ownership did not constrain underlying column access.");
        await using var runtime = await Runtime();
        Check(await Value<string>(runtime, "SELECT current_user") == "spike_runtime", "Runtime test must use its real login.");
        await Rejected("42501", () => Execute(runtime, "SELECT id FROM spike_data.grants WHERE false"));
        await Rejected("42501", () => Execute(runtime, "SELECT id FROM spike_data.assets WHERE false"));
        await Rejected("42501", () => Execute(runtime, "UPDATE spike_data.assets SET display_name=display_name WHERE false"));
        await Rejected("42501", () => Execute(runtime, "SET ROLE spike_read_owner"));
    }

    private async Task MinimumLock()
    {
        await using var connection = await Admin();
        await Execute(connection, "SET ROLE spike_reader_without_lock");
        await Rejected("42501", () => Execute(connection, "SELECT id FROM spike_data.accounts WHERE id=$1 FOR SHARE", AccountX));
        await Execute(connection, "RESET ROLE; SET ROLE spike_read_owner");
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            Check(await Value<Guid>(connection, "SELECT id FROM spike_data.accounts WHERE id=$1 FOR SHARE", AccountX) == AccountX,
                "Narrow lock failed.");
            await transaction.CommitAsync();
        }
        await Rejected("42501", () => Execute(connection, "UPDATE spike_data.accounts SET active=false WHERE id=$1", AccountX));
        await Rejected("42501", () => Execute(connection, "UPDATE spike_data.accounts SET lock_slot=1 WHERE id=$1", AccountX));
        await Rejected("42501", () => Execute(connection, "UPDATE spike_data.accounts SET lock_slot=0 WHERE id=$1", AccountX));
        await Rejected("42501", () => Execute(connection, "UPDATE spike_data.grants SET revoked=true WHERE account_id=$1", AccountX));
        Console.WriteLine("  SQLSTATE 42501 enforced for missing lock privilege, protected columns and guarded lock slot.");
    }

    private async Task Isolation()
    {
        await using var runtime = await Runtime();
        var x = await CommittedRead(runtime, AccountX, SessionX, AssociationX);
        var y = await CommittedRead(runtime, AccountY, SessionY, AssociationY);
        Check(x is ["Synthetic X display"] && y is ["Synthetic Y display"], "Shared terminal rows crossed authorization scope.");
        await DeniedRead(runtime, AccountX, SessionX, AssociationY);
        await DeniedRead(runtime, AccountY, SessionY, AssociationX);
        await using var admin = await Admin();
        await Execute(admin, "UPDATE spike_data.proofs SET valid=false WHERE association_id=$1", AssociationX);
        try { await DeniedRead(runtime, AccountX, SessionX, AssociationX); }
        finally { await Execute(admin, "UPDATE spike_data.proofs SET valid=true WHERE association_id=$1", AssociationX); }
    }

    private async Task AccountSession()
    {
        await using var runtime = await Runtime();
        await DeniedRead(runtime, AccountX, SessionY, AssociationX);
        await DeniedRead(runtime, AccountY, SessionX, AssociationY);
        await DeniedRead(runtime, AccountX, Guid.Empty, AssociationX);
        await using var admin = await Admin();
        await Execute(admin, "UPDATE spike_data.sessions SET stamp='obsolete-test-stamp' WHERE id=$1", SessionX);
        try { await DeniedRead(runtime, AccountX, SessionX, AssociationX); }
        finally { await Execute(admin, "UPDATE spike_data.sessions SET stamp='stamp-x' WHERE id=$1", SessionX); }
        await Execute(admin, "UPDATE spike_data.sessions SET idle_expires=clock_timestamp() WHERE id=$1", SessionX);
        try { await DeniedRead(runtime, AccountX, SessionX, AssociationX); }
        finally { await Execute(admin, "UPDATE spike_data.sessions SET idle_expires=clock_timestamp()+interval '5 minutes' WHERE id=$1", SessionX); }
        await Execute(admin, "UPDATE spike_data.accounts SET active=false WHERE id=$1", AccountX);
        try { await DeniedRead(runtime, AccountX, SessionX, AssociationX); }
        finally { await Execute(admin, "UPDATE spike_data.accounts SET active=true WHERE id=$1", AccountX); }
    }

    private async Task Binding()
    {
        await using var runtime = await Runtime();
        Func<ReadRequest, ReadRequest>[] changes =
        [
            r => r with { Signature = new byte[32] },
            r => r with { Account = AccountY, Session = SessionY },
            r => r with { Association = AssociationY },
            r => r with { Operation = "customer.inventory.history.read" },
            r => r with { Projection = "internal" },
            r => Sign(r with { Expires = r.Expires - 60 }),
            r => Sign(r with { Projection = "internal" })
        ];
        foreach (var change in changes)
        {
            await using var transaction = await runtime.BeginTransactionAsync();
            var request = await BeginRequest(runtime, AccountX, SessionX, AssociationX);
            await Rejected("42501", () => Read(runtime, change(request)));
            await transaction.RollbackAsync();
        }
        await using var context = await runtime.BeginTransactionAsync();
        await Execute(runtime, "SELECT set_config('spike.actor', $1, true)", AccountX.ToString("D"));
        var unsigned = (await BeginRequest(runtime, AccountX, SessionX, AssociationX)) with { Signature = [] };
        await Rejected("42501", () => Read(runtime, unsigned));
        await context.RollbackAsync();
    }

    private async Task Replay()
    {
        await using var original = await Runtime();
        ReadRequest used;
        await using (var transaction = await original.BeginTransactionAsync())
        {
            used = await BeginRequest(original, AccountX, SessionX, AssociationX);
            await using var other = await Runtime();
            await Rejected("42501", () => Read(other, used));
            Check((await Read(original, used)).Length == 1, "Original request should succeed.");
            await transaction.SaveAsync("repeat");
            await Rejected("42501", () => Read(original, used));
            await transaction.RollbackAsync("repeat");
            await transaction.CommitAsync();
        }
        await Rejected("42501", () => Read(original, used));
        await using var next = await Runtime();
        await Rejected("42501", () => Read(next, used));

        ReadRequest unconsumed;
        await using (var transaction = await original.BeginTransactionAsync())
        {
            unconsumed = await BeginRequest(original, AccountX, SessionX, AssociationX);
            await transaction.CommitAsync();
        }
        await using var freshTransaction = await original.BeginTransactionAsync();
        await Rejected("42501", () => Read(original, unconsumed));
        await freshTransaction.RollbackAsync();
    }

    private async Task SearchPath()
    {
        await using var runtime = await Runtime();
        await using var transaction = await runtime.BeginTransactionAsync();
        await Execute(runtime, "SET LOCAL search_path = pg_temp, public");
        var result = await Read(runtime, await BeginRequest(runtime, AccountX, SessionX, AssociationX));
        Check(result is ["Synthetic X display"], "Caller schema path affected projection.");
        await transaction.CommitAsync();
    }

    private async Task ReadFirst()
    {
        await using var reader = await Runtime();
        await using var revoker = await Admin();
        await using var observer = await Admin();
        await using var readTransaction = await reader.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await using var revokeTransaction = await revoker.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var rows = await Read(reader, await BeginRequest(reader, AccountX, SessionX, AssociationX));
        Check(rows is ["Synthetic X display"], "Reader did not obtain the authorized row.");
        var pending = Execute(revoker, "UPDATE spike_data.grants SET revoked=true WHERE account_id=$1", AccountX);
        await WaitForBlock(observer, revoker.ProcessID, reader.ProcessID);
        await readTransaction.CommitAsync();
        await pending;
        await revokeTransaction.CommitAsync();
        await DeniedRead(reader, AccountX, SessionX, AssociationX);
        Console.WriteLine("  pg_blocking_pids confirmed revoke blocked by reader.");
        await Execute(observer, "UPDATE spike_data.grants SET revoked=false WHERE account_id=$1", AccountX);
    }

    private async Task RevokeFirst()
    {
        await using var reader = await Runtime();
        await using var revoker = await Admin();
        await using var observer = await Admin();
        await using var readTransaction = await reader.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await using var revokeTransaction = await revoker.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await Execute(revoker, "UPDATE spike_data.grants SET revoked=true WHERE account_id=$1", AccountY);
        var request = await BeginRequest(reader, AccountY, SessionY, AssociationY);
        var pending = Read(reader, request);
        await WaitForBlock(observer, reader.ProcessID, revoker.ProcessID);
        await revokeTransaction.CommitAsync();
        await Rejected("42501", () => pending);
        await readTransaction.RollbackAsync();
        Console.WriteLine("  pg_blocking_pids confirmed read blocked by revoker; post-commit SQLSTATE 42501.");
        await Execute(observer, "UPDATE spike_data.grants SET revoked=false WHERE account_id=$1", AccountY);
    }

    private Task ImmediateAudit() => AuditFailure("immediate", "23514");
    private Task DeferredAudit() => AuditFailure("deferred", "23503");

    private async Task AuditFailure(string mode, string state)
    {
        await using var runtime = await Runtime();
        await using var admin = await Admin();
        var before = await Value<long>(admin, "SELECT count(*) FROM spike_data.audit_events");
        var challengeCount = await Value<long>(admin, "SELECT count(*) FROM spike_data.challenges");
        await Execute(admin, "UPDATE spike_data.audit_control SET mode=$1 WHERE association_id=$2", mode, AssociationX);
        var response = await PublishAfterCommit(runtime);
        Check(response.SqlState == state && response.Visible is null, "Expected audit failure with no visible response.");
        Check(response.Staged == (mode == "deferred"), "Unexpected pre-commit buffer observation.");
        Check(await Value<long>(admin, "SELECT count(*) FROM spike_data.audit_events") == before, "Audit survived rollback.");
        Check(await Value<long>(admin, "SELECT count(*) FROM spike_data.challenges") == challengeCount, "Challenge state survived rollback.");
        Console.WriteLine($"  SQLSTATE {state}; buffered={response.Staged}; published=false; challenge and audit rolled back.");
        await Execute(admin, "UPDATE spike_data.audit_control SET mode='ok' WHERE association_id=$1", AssociationX);
        Check((await CommittedRead(runtime, AccountX, SessionX, AssociationX)).Length == 1, "Recovery read failed.");
        Check(await Value<long>(admin, "SELECT count(*) FROM spike_data.audit_events") == before + 1, "Successful read audit missing.");
    }

    private async Task<(string? SqlState, bool Staged, string[]? Visible)> PublishAfterCommit(NpgsqlConnection connection)
    {
        var staged = false;
        try
        {
            await using var transaction = await connection.BeginTransactionAsync();
            var buffer = await Read(connection, await BeginRequest(connection, AccountX, SessionX, AssociationX));
            staged = buffer.Length != 0;
            await transaction.CommitAsync();
            return (null, staged, buffer);
        }
        catch (PostgresException error)
        {
            return (error.SqlState, staged, null);
        }
    }

    private static async Task WaitForBlock(NpgsqlConnection observer, int waiting, int blocking)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (await Value<bool>(observer, "SELECT $1=ANY(pg_blocking_pids($2))", blocking, waiting)) return;
            await Task.Delay(20);
        }
        throw new InvalidOperationException("Expected PostgreSQL blocker did not appear.");
    }

    private async Task DeniedRead(NpgsqlConnection connection, Guid account, Guid session, Guid association)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        var request = await BeginRequest(connection, account, session, association);
        await Rejected("42501", () => Read(connection, request));
        await transaction.RollbackAsync();
    }

    private async Task<string[]> CommittedRead(NpgsqlConnection connection, Guid account, Guid session, Guid association)
    {
        await using var transaction = await connection.BeginTransactionAsync();
        var rows = await Read(connection, await BeginRequest(connection, account, session, association));
        await transaction.CommitAsync();
        return rows;
    }

    private async Task<ReadRequest> BeginRequest(NpgsqlConnection connection, Guid account, Guid session, Guid association)
    {
        var challenge = await Value<Guid>(connection, "SELECT spike_access.open_read()");
        var now = await Value<long>(connection, "SELECT floor(extract(epoch FROM clock_timestamp()))::bigint");
        return Sign(new(challenge, account, session, association, Operation, Projection, now + 20, []));
    }

    // This harness stands in for the trusted A2-side issuer. Runtime has no signing routine or key read.
    private ReadRequest Sign(ReadRequest request)
    {
        var canonical = string.Join('|', "c1-c1a-v1", request.Challenge.ToString("D"), request.Account.ToString("D"),
            request.Session.ToString("D"), request.Association.ToString("D"), request.Operation, request.Projection,
            request.Expires.ToString(CultureInfo.InvariantCulture));
        return request with { Signature = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(canonical)) };
    }

    private static async Task<string[]> Read(NpgsqlConnection connection, ReadRequest request)
    {
        await using var command = Command(connection, ReadSql, request.Challenge, request.Account, request.Session,
            request.Association, request.Operation, request.Projection, request.Expires, request.Signature);
        await using var reader = await command.ExecuteReaderAsync();
        Check(reader.FieldCount == 2 && reader.GetName(0) == "asset_id" && reader.GetName(1) == "display_name",
            "Projection exposed unexpected columns.");
        var names = new List<string>();
        while (await reader.ReadAsync()) names.Add(reader.GetString(1));
        return [.. names];
    }

    private static async Task Rejected(string state, Func<Task> action)
    {
        try { await action(); }
        catch (PostgresException error) when (error.SqlState == state) { return; }
        throw new InvalidOperationException($"Expected SQLSTATE {state}.");
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var parameter in parameters) command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        return command;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        await using var command = Command(connection, sql, parameters);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<T> Value<T>(NpgsqlConnection connection, string sql, params object[] parameters)
    {
        await using var command = Command(connection, sql, parameters);
        return (T)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Expected a database value."));
    }

    private static void Check(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }

    private sealed class Secret : IDisposable
    {
        internal byte[] Bytes { get; } = RandomNumberGenerator.GetBytes(32);
        public void Dispose() => CryptographicOperations.ZeroMemory(Bytes);
    }
}
