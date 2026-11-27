using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using Npgsql;
using NpgsqlTypes;
using static PostgresNativeVerifier.VerifierFixture;

namespace PostgresNativeVerifier;

internal static class VerifierCases
{
    // Version one offsets for cases that cannot be encoded by the canonical writer.
    private const int VersionOffset = 9;
    private const int ProfileOffset = 127;
    private const int OperationOffset = 129;
    private const int PolicyVersionOffset = 133;
    private const int ProjectionOffset = 135;
    private const int AccessModeOffset = 136;
    private const int ReadKindOffset = 137;
    private const int PresenceOffset = 154;
    private const int ExpiryOffset = 234;

    private const string ConsumeThenSleep = """
        WITH result AS MATERIALIZED (
            SELECT c3a2b_api.verify_and_consume($1, $2) AS accepted
        )
        SELECT pg_catalog.pg_sleep(CASE WHEN accepted THEN 10.0 ELSE 0.0 END) FROM result
        """;

    internal static int Run(VerifierFixture fixture) =>
        CheckNative(fixture.Admin) + CheckOperations(fixture) + CheckProofRejections(fixture)
        + CheckPayloadRejections(fixture) + CheckReplay(fixture);

    private static int CheckNative(NpgsqlConnection admin)
    {
        byte[] tag = Enumerable.Range(1, InventoryProofEnvelopeCodec.TagLength).Select(value => (byte)value).ToArray();
        byte[] shortTag = tag[..^1];
        byte[] longTag = [.. tag, 0];
        byte[] zeroTag = new byte[InventoryProofEnvelopeCodec.TagLength];
        (string Label, byte[]? Left, byte[]? Right, bool Expected)[] cases =
        [
            ("equal 32-byte values", tag, tag.ToArray(), true),
            ("equal all-zero 32-byte values", zeroTag, zeroTag.ToArray(), true),
            ("first byte differs", tag, Flip(tag, 0), false),
            ("middle byte differs", tag, Flip(tag, tag.Length / 2), false),
            ("last byte differs", tag, Flip(tag, tag.Length - 1), false),
            ("left value too short", shortTag, tag, false),
            ("right value too short", tag, shortTag, false),
            ("both values too short", shortTag, shortTag, false),
            ("both values empty", [], [], false),
            ("left value too long", longTag, tag, false),
            ("right value too long", tag, longTag, false),
            ("both values too long", longTag, longTag, false),
            ("left value null", null, tag, false),
            ("right value null", tag, null, false),
            ("both values null", null, null, false)
        ];

        foreach (var (label, left, right, expected) in cases)
        {
            using var command = new NpgsqlCommand("SELECT c3a2b_native.equal_tag($1, $2)", admin);
            AddBytes(command, left);
            AddBytes(command, right);
            Checks.Require(command.ExecuteScalar() is bool value && value == expected, $"Native comparison failed for {label}.");
        }
        return cases.Length + CheckStoredNativeInputs(admin, tag);
    }

    private static int CheckStoredNativeInputs(NpgsqlConnection admin, byte[] tag)
    {
        using var transaction = admin.BeginTransaction();
        Execute(admin, """
            CREATE TEMP TABLE c3a2b_native_tag_probe (
                external_tag bytea NOT NULL, compressed_tag bytea COMPRESSION pglz NOT NULL
            ) ON COMMIT DROP;
            ALTER TABLE pg_temp.c3a2b_native_tag_probe ALTER COLUMN external_tag SET STORAGE EXTERNAL
            """, transaction);
        byte[] oversizedTag = new byte[8192];
        Execute(admin, """
            INSERT INTO pg_temp.c3a2b_native_tag_probe VALUES ($1, $1)
            """, transaction, oversizedTag);
        Checks.Require(Equals(true, Scalar(admin, """
            SELECT pg_catalog.octet_length(external_tag) = $1
                AND pg_catalog.pg_column_toast_chunk_id(external_tag) IS NOT NULL
                AND pg_catalog.pg_column_compression(external_tag) IS NULL
            FROM pg_temp.c3a2b_native_tag_probe
            """, transaction, oversizedTag.Length)), "The oversized bytea was not stored externally without compression.");
        Checks.Require(Equals(true, Scalar(admin, """
            SELECT c3a2b_native.equal_tag(external_tag, $1) IS FALSE
                AND c3a2b_native.equal_tag($1, external_tag) IS FALSE
            FROM pg_temp.c3a2b_native_tag_probe
            """, transaction, tag)), "The native comparison did not reject an externally stored oversized bytea.");
        Checks.Require(Equals(true, Scalar(admin, """
            SELECT pg_catalog.octet_length(compressed_tag) = $1
                AND pg_catalog.pg_column_compression(compressed_tag) = 'pglz'
            FROM pg_temp.c3a2b_native_tag_probe
            """, transaction, oversizedTag.Length)), "The oversized bytea was not stored with PGLZ compression.");
        Checks.Require(Equals(true, Scalar(admin, """
            SELECT c3a2b_native.equal_tag(compressed_tag, $1) IS FALSE
                AND c3a2b_native.equal_tag($1, compressed_tag) IS FALSE
            FROM pg_temp.c3a2b_native_tag_probe
            """, transaction, tag)), "The native comparison did not reject a compressed oversized bytea.");
        return 2;
    }

    private static int CheckOperations(VerifierFixture fixture)
    {
        using var customer = fixture.Open(Executor);
        using var personnel = fixture.Open(History);
        (InventoryProofOperationCode Operation, NpgsqlConnection Allowed, NpgsqlConnection Other)[] operations =
        [
            (InventoryProofOperationCode.CustomerCurrent, customer, personnel),
            (InventoryProofOperationCode.CustomerHistorical, customer, personnel),
            (InventoryProofOperationCode.PersonnelCurrent, personnel, customer),
            (InventoryProofOperationCode.PersonnelHistorical, personnel, customer)
        ];
        InventoryReadKind[] kinds = [InventoryReadKind.List, InventoryReadKind.Count];
        foreach (var (operation, allowed, other) in operations)
            foreach (var kind in kinds)
                CheckOperation(fixture, allowed, other, operation, kind);
        // One valid proof, one actor rejection and one terminal rejection per combination.
        return operations.Length * kinds.Length * 3;
    }

    private static void CheckOperation(VerifierFixture fixture, NpgsqlConnection allowed, NpgsqlConnection other,
        InventoryProofOperationCode operation, InventoryReadKind kind)
    {
        ProofAttempt attempt;
        using (var transaction = allowed.BeginTransaction())
        {
            attempt = fixture.Challenge(allowed, transaction, operation, kind)
                ?? throw new TestFailure($"No challenge for {operation} / {kind}.");
            Checks.Require(Verify(allowed, transaction, fixture.Seal(attempt), attempt.Payload),
                $"A valid proof for {operation} / {kind} was rejected.");
        }

        var fields = attempt.Fields;
        var request = InventoryProofPayloadCodec.Decode(attempt.Payload, fields.Operation, kind, fields.Scope);
        var withoutTerminal = InventoryProofPayloadCodec.Encode(request with { Filter = request.Filter with { TerminalId = null } },
            fields.Operation, kind, fields.Scope);
        var wrongScope = fields.Scope with { TerminalId = Guid.NewGuid() };
        var wrongTerminal = InventoryProofPayloadCodec.Encode(
            request with { Filter = request.Filter with { TerminalId = wrongScope.TerminalId } },
            fields.Operation, kind, wrongScope);
        using (var otherTransaction = other.BeginTransaction())
        {
            Checks.Require(fixture.Challenge(other, otherTransaction, operation, kind, withoutTerminal) is null,
                $"An incompatible actor obtained a challenge for {operation} / {kind}.");
        }

        using var next = allowed.BeginTransaction();
        Checks.Require(fixture.Challenge(allowed, next, operation, kind, wrongTerminal) is null,
            $"The challenge accepted a canonical request for a different terminal for {operation} / {kind}.");
        var control = fixture.Challenge(allowed, next, operation, kind, withoutTerminal)
            ?? throw new TestFailure($"The compatible actor could not open the same request for {operation} / {kind}.");
        var controlProof = fixture.Seal(control);
        Checks.Require(!Verify(allowed, next, controlProof, wrongTerminal),
            $"The verifier accepted a canonical payload for a different terminal for {operation} / {kind}.");
        Checks.Require(Verify(allowed, next, controlProof, control.Payload),
            $"The verifier rejected the valid control for {operation} / {kind}.");
    }

    private static int CheckProofRejections(VerifierFixture fixture)
    {
        (string Label, Func<InventoryProofEnvelope, InventoryProofEnvelope> Mutate)[] bindings =
        [
            ("wrong kid", fields => fields with { Domain = fields.Domain with { KeyId = Guid.NewGuid() } }),
            ("wrong audience", fields => fields with { Domain = fields.Domain with { Audience = Guid.NewGuid() } }),
            ("wrong epoch", fields => fields with { Domain = fields.Domain with { DatabaseEpoch = Guid.NewGuid() } }),
            ("wrong executor", fields => fields with { Domain = fields.Domain with { ExecutorId = Guid.NewGuid() } }),
            ("wrong account", fields => fields with { AccountId = Guid.NewGuid() }),
            ("wrong session", fields => fields with { SessionId = Guid.NewGuid() }),
            ("wrong terminal", fields => fields with { Scope = fields.Scope with { TerminalId = Guid.NewGuid() } }),
            ("wrong organization", fields => fields with { Scope = fields.Scope with { OrganizationId = Guid.NewGuid() } }),
            ("wrong association", fields => fields with { Scope = fields.Scope with { AssociationId = Guid.NewGuid() } }),
            ("wrong PID", fields => fields with { Challenge = fields.Challenge with { BackendPid = fields.Challenge.BackendPid + 1 } }),
            ("wrong xid", fields => fields with { Challenge = fields.Challenge with { TransactionId = fields.Challenge.TransactionId + 1 } }),
            ("wrong nonce", fields => fields with { Challenge = fields.Challenge with { Nonce = fields.Challenge.Nonce + 1 } }),
            ("wrong read kind", fields => fields with { Kind = InventoryReadKind.Count }),
            ("different canonical issuance window", fields => fields with
            {
                Challenge = fields.Challenge with
                {
                    IssuedAtUtc = fields.Challenge.IssuedAtUtc.AddTicks(-10),
                    ExpiresAtUtc = fields.Challenge.ExpiresAtUtc.AddTicks(-10)
                }
            })
        ];
        (string Label, int Offset, byte Mask)[] noncanonical =
        [
            ("bad magic", 0, 1),
            ("unknown protocol version", VersionOffset, 1),
            ("unknown authentication profile", ProfileOffset, 1),
            ("changed operation code", OperationOffset, 3),
            ("changed policy version", PolicyVersionOffset, 1),
            ("changed projection", ProjectionOffset, 3),
            ("changed access mode", AccessModeOffset, 3),
            ("unsupported read kind", ReadKindOffset, 3),
            ("unknown scope presence bit", PresenceOffset, 128),
            ("missing scope presence bit with nonzero identifier", PresenceOffset, 1),
            ("incorrect signed expiry duration", ExpiryOffset, 1)
        ];
        (string Label, Func<byte[], byte[]> Mutate)[] wire =
        [
            ("empty wire", _ => []),
            ("truncated body", proof => proof[..(InventoryProofEnvelopeCodec.BodyLength - 1)]),
            ("missing tag", proof => proof[..InventoryProofEnvelopeCodec.BodyLength]),
            ("truncated tag", proof => proof[..^1]),
            ("trailing wire byte", proof => [.. proof, 0]),
            ("wrong first tag byte", proof => Flip(proof, InventoryProofEnvelopeCodec.BodyLength)),
            ("wrong last tag byte", proof => Flip(proof, proof.Length - 1))
        ];

        using var connection = fixture.Open();
        foreach (var (label, mutate) in bindings)
            RejectProof(fixture, connection, label, attempt => fixture.SealBody(
                InventoryProofEnvelopeCodec.EncodeBody(mutate(attempt.Fields))));
        foreach (var (label, offset, mask) in noncanonical)
            RejectProof(fixture, connection, label, attempt => fixture.SealBody(
                Flip(InventoryProofEnvelopeCodec.EncodeBody(attempt.Fields), offset, mask)));
        foreach (var (label, mutate) in wire)
            RejectProof(fixture, connection, label, attempt => mutate(fixture.Seal(attempt)));

        RejectProof(fixture, connection, "correct body and different signing key", attempt =>
        {
            var alternateKey = RandomNumberGenerator.GetBytes(32);
            try
            {
                return fixture.SealBody(InventoryProofEnvelopeCodec.EncodeBody(attempt.Fields), alternateKey);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(alternateKey);
            }
        });
        return bindings.Length + noncanonical.Length + wire.Length + 1;
    }

    private static int CheckPayloadRejections(VerifierFixture fixture)
    {
        using var connection = fixture.Open();
        (string Label, bool ChangeSignedDigest)[] bindings =
        [
            ("A valid proof was accepted for a different canonical request.", false),
            ("A different canonical request was accepted with a newly signed digest.", true)
        ];
        foreach (var (label, changeSignedDigest) in bindings)
        {
            using var transaction = connection.BeginTransaction();
            var attempt = Challenge(fixture, connection, transaction);
            var changedRequest = InventoryProofPayloadCodec.Encode(
                new InventoryProofRequest(new InventoryFilter(Search: "different synthetic request")),
                attempt.Fields.Operation, attempt.Fields.Kind, attempt.Fields.Scope);
            var fields = changeSignedDigest
                ? attempt.Fields with { RequestDigest = ImmutableArray.Create(SHA256.HashData(changedRequest)) }
                : attempt.Fields;
            Checks.Require(!Verify(connection, transaction, fixture.SealBody(InventoryProofEnvelopeCodec.EncodeBody(fields)),
                changedRequest), label);
            Checks.Require(Verify(connection, transaction, fixture.Seal(attempt), attempt.Payload),
                "A valid request could not consume its challenge after a request-binding rejection.");
        }

        // Canonical current list with an empty filter and default options.
        byte[] defaultList = [0, 1, 0, 0, (byte)InventorySort.DisplayNameAscending, 0, 100,
            (byte)InventoryDistinctField.AssetDisplayName];
        (string Label, byte[] Payload)[] malformed =
        [
            ("empty payload", []),
            ("unsupported payload version", Flip(defaultList, 1)),
            ("unsupported payload presence bit", Flip(defaultList, 2, 128)),
            ("truncated payload", defaultList[..^1]),
            ("trailing payload byte", [.. defaultList, 0]),
            ("inactive distinct option", Flip(defaultList, defaultList.Length - 1, 3)),
            ("zero page size", Flip(defaultList, defaultList.Length - 2, 100)),
            ("invalid UTF-8 search", [.. defaultList[..3], 16, 0, 1, 0xFF, .. defaultList[4..]]),
            ("NUL search", [.. defaultList[..3], 16, 0, 1, 0x00, .. defaultList[4..]]),
            ("non-NFC search", [.. defaultList[..3], 16, 0, 3, 0x65, 0xCC, 0x81, .. defaultList[4..]]),
            ("oversized payload", new byte[InventoryProofPayloadCodec.MaximumPayloadSize + 1])
        ];
        foreach (var (label, payload) in malformed)
        {
            using var transaction = connection.BeginTransaction();
            Checks.Require(fixture.Challenge(connection, transaction, payload: payload) is null, $"Challenge accepted {label}.");
            var attempt = fixture.Challenge(connection, transaction, payload: defaultList)
                ?? throw new TestFailure("The canonical list request did not receive a challenge.");
            var fields = attempt.Fields with { RequestDigest = ImmutableArray.Create(SHA256.HashData(payload)) };
            Checks.Require(!Verify(connection, transaction,
                    fixture.SealBody(InventoryProofEnvelopeCodec.EncodeBody(fields)), payload),
                $"Verifier accepted {label}.");
            Checks.Require(Verify(connection, transaction, fixture.Seal(attempt), attempt.Payload),
                $"The valid proof was rejected after {label}.");
        }
        return bindings.Length + (2 * malformed.Length);
    }

    private static int CheckReplay(VerifierFixture fixture)
    {
        using var connection = fixture.Open();
        CheckSecondUse(fixture, connection);
        CheckSeparateBackend(fixture, connection);
        CheckNewTransaction(fixture, connection);
        CheckPoolReuse(fixture);
        CheckSavepointConsumption(fixture, connection);
        CheckSavepointIssuance(fixture, connection);
        CheckQueryFailure(fixture, connection);
        CheckExpiry(fixture, connection);
        CheckCancellation(fixture, connection);
        CheckStatementTimeout(fixture, connection);
        return 10;
    }

    private static void CheckSecondUse(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        Checks.Require(Verify(connection, transaction, proof, attempt.Payload), "Initial proof consumption failed.");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "A second consumption of the proof succeeded in the same transaction.");
        RequireUnexpired(connection, transaction, attempt);
    }

    private static void CheckSeparateBackend(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var original = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, original);
        var proof = fixture.Seal(attempt);
        using var otherConnection = fixture.Open();
        using var unrelated = otherConnection.BeginTransaction();
        var other = Challenge(fixture, otherConnection, unrelated);
        var identity = ReadIdentity(connection, original);
        var otherIdentity = ReadIdentity(otherConnection, unrelated);
        Checks.Require(otherIdentity.Pid != identity.Pid && otherIdentity.Xid != identity.Xid,
            "The unrelated transaction lacked a distinct backend and top-level xid.");
        Checks.Require(!Verify(otherConnection, unrelated, proof, attempt.Payload),
            "Another live backend consumed an unrelated proof.");
        Checks.Require(Verify(otherConnection, unrelated, fixture.Seal(other), other.Payload),
            "The other backend's own proof was rejected.");
        Checks.Require(Verify(connection, original, proof, attempt.Payload),
            "The original backend's proof was rejected after the unrelated attempt.");
    }

    private static void CheckNewTransaction(VerifierFixture fixture, NpgsqlConnection connection)
    {
        ProofAttempt attempt;
        byte[] proof;
        (int Pid, ulong Xid) identity;
        using (var original = connection.BeginTransaction())
        {
            attempt = Challenge(fixture, connection, original);
            proof = fixture.Seal(attempt);
            identity = ReadIdentity(connection, original);
            original.Commit();
        }

        using var next = connection.BeginTransaction();
        var different = ReadIdentity(connection, next);
        Checks.Require(identity.Pid == different.Pid && identity.Xid != different.Xid,
            "The same physical connection did not allocate a new top-level xid.");
        Checks.Require(!Verify(connection, next, proof, attempt.Payload),
            "A new transaction used an earlier proof without opening a challenge.");
        var fresh = Challenge(fixture, connection, next);
        Checks.Require(!Verify(connection, next, proof, attempt.Payload),
            "A new challenge made an earlier transaction's proof reusable.");
        RequireUnexpired(connection, next, attempt);
        Checks.Require(Verify(connection, next, fixture.Seal(fresh), fresh.Payload),
            "A new transaction's valid proof was rejected.");
    }

    private static void CheckPoolReuse(VerifierFixture fixture)
    {
        using var pool = fixture.Pool();
        ProofAttempt attempt;
        byte[] proof;
        (int Pid, ulong Xid) identity;
        using (var original = pool.OpenConnection())
        using (var transaction = original.BeginTransaction())
        {
            attempt = Challenge(fixture, original, transaction);
            proof = fixture.Seal(attempt);
            identity = ReadIdentity(original, transaction);
            transaction.Commit();
        }

        using var reused = pool.OpenConnection();
        using var next = reused.BeginTransaction();
        var reusedIdentity = ReadIdentity(reused, next);
        Checks.Require(identity.Pid == reusedIdentity.Pid && identity.Xid != reusedIdentity.Xid,
            "The new pool lease did not reuse the backend with a new top-level xid.");
        var fresh = Challenge(fixture, reused, next);
        Checks.Require(!Verify(reused, next, proof, attempt.Payload),
            "A new lease of the same physical backend reused a previous proof.");
        RequireUnexpired(reused, next, attempt);
        Checks.Require(Verify(reused, next, fixture.Seal(fresh), fresh.Payload),
            "The new pool lease's own proof was rejected.");
    }

    private static void CheckSavepointConsumption(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        var identity = ReadIdentity(connection, transaction);
        transaction.Save("before_consume");
        Checks.Require(Verify(connection, transaction, proof, attempt.Payload),
            "A valid proof failed to consume inside a savepoint.");
        transaction.Rollback("before_consume");
        Checks.Require(identity == ReadIdentity(connection, transaction), "Savepoint rollback changed the backend or top-level xid.");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "Savepoint rollback made a consumed proof reusable.");
        RequireUnexpired(connection, transaction, attempt);
    }

    private static void CheckSavepointIssuance(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        transaction.Save("before_challenge");
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        Checks.Require(Verify(connection, transaction, proof, attempt.Payload),
            "The proof issued inside a savepoint failed to consume.");
        transaction.Rollback("before_challenge");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "Rolling back through challenge issuance revived the old proof.");
        var fresh = Challenge(fixture, connection, transaction);
        Checks.Require(fresh.Fields.Challenge.Nonce != attempt.Fields.Challenge.Nonce,
            "Challenge issuance rollback recycled the old nonce.");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "A new challenge after issuance rollback revived the old proof.");
        RequireUnexpired(connection, transaction, attempt);
        Checks.Require(Verify(connection, transaction, fixture.Seal(fresh), fresh.Payload),
            "The fresh proof after issuance rollback was rejected.");
    }

    private static void CheckQueryFailure(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        transaction.Save("before_failure");
        using var command = Command(connection, """
            WITH result AS MATERIALIZED (
                SELECT c3a2b_api.verify_and_consume($1, $2) AS accepted
            )
            SELECT 1 / CASE WHEN accepted THEN 0 ELSE 1 END FROM result
            """, transaction, proof, attempt.Payload);
        ExpectSqlState(() => command.ExecuteScalar(), PostgresErrorCodes.DivisionByZero,
            "The combined query did not reach its synthetic error after proof acceptance.");
        transaction.Rollback("before_failure");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "Recovering from a failed query made the consumed proof reusable.");
        RequireUnexpired(connection, transaction, attempt);
    }

    private static void CheckExpiry(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        Execute(connection, "SELECT pg_catalog.pg_sleep(5.2)", transaction);
        Checks.Require(!IsUnexpired(connection, transaction, attempt), "The expiry test did not reach the proof expiry.");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload), "An expired, unused proof was accepted.");
    }

    private static void CheckCancellation(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        transaction.Save("before_cancel");
        using var command = Command(connection, ConsumeThenSleep, transaction, proof, attempt.Payload);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(750));
        try
        {
            command.ExecuteNonQueryAsync(cancellation.Token).GetAwaiter().GetResult();
            throw new TestFailure("Client cancellation was not observed during the combined query.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            ExpectSqlState(() => ReadIdentity(connection, transaction), PostgresErrorCodes.InFailedSqlTransaction,
                "Client cancellation did not abort the PostgreSQL transaction.");
        }
        transaction.Rollback("before_cancel");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "Recovering from client cancellation made the proof reusable.");
        RequireUnexpired(connection, transaction, attempt);
    }

    private static void CheckStatementTimeout(VerifierFixture fixture, NpgsqlConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        var proof = fixture.Seal(attempt);
        transaction.Save("before_timeout");
        Execute(connection, "SET LOCAL statement_timeout = '750ms'", transaction);
        using var command = Command(connection, ConsumeThenSleep, transaction, proof, attempt.Payload);
        ExpectSqlState(() => command.ExecuteNonQuery(), PostgresErrorCodes.QueryCanceled,
            "PostgreSQL statement timeout was not observed during the combined query.");
        transaction.Rollback("before_timeout");
        Checks.Require(!Verify(connection, transaction, proof, attempt.Payload),
            "Recovering from statement timeout made the proof reusable.");
        RequireUnexpired(connection, transaction, attempt);
    }

    private static void RejectProof(VerifierFixture fixture, NpgsqlConnection connection, string label,
        Func<ProofAttempt, byte[]> makeProof)
    {
        using var transaction = connection.BeginTransaction();
        var attempt = Challenge(fixture, connection, transaction);
        Checks.Require(!Verify(connection, transaction, makeProof(attempt), attempt.Payload),
            $"Verifier accepted {label}.");
        Checks.Require(Verify(connection, transaction, fixture.Seal(attempt), attempt.Payload),
            $"The valid proof was rejected after {label}.");
    }

    private static ProofAttempt Challenge(VerifierFixture fixture, NpgsqlConnection connection, NpgsqlTransaction transaction) =>
        fixture.Challenge(connection, transaction) ?? throw new TestFailure("No challenge for a valid customer current list.");

    private static void AddBytes(NpgsqlCommand command, byte[]? value) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bytea, Value = (object?)value ?? DBNull.Value });

    private static (int Pid, ulong Xid) ReadIdentity(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        using var command = new NpgsqlCommand(
            "SELECT pg_catalog.pg_backend_pid(), pg_catalog.pg_current_xact_id()::text", connection, transaction);
        using var result = command.ExecuteReader();
        Checks.Require(result.Read(), "Missing PostgreSQL transaction identity.");
        return (result.GetInt32(0), ulong.Parse(result.GetString(1), CultureInfo.InvariantCulture));
    }

    private static bool IsUnexpired(NpgsqlConnection connection, NpgsqlTransaction transaction, ProofAttempt attempt)
    {
        using var command = new NpgsqlCommand("SELECT pg_catalog.clock_timestamp() < $1", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter
        {
            NpgsqlDbType = NpgsqlDbType.TimestampTz,
            Value = attempt.Fields.Challenge.ExpiresAtUtc
        });
        return command.ExecuteScalar() is bool unexpired && unexpired;
    }

    private static void RequireUnexpired(NpgsqlConnection connection, NpgsqlTransaction transaction, ProofAttempt attempt) =>
        Checks.Require(IsUnexpired(connection, transaction, attempt), "Proof expiry masked a replay rejection.");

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

    private static byte[] Flip(byte[] source, int offset, byte mask = 1)
    {
        var copy = source.ToArray();
        copy[offset] ^= mask;
        return copy;
    }
}
