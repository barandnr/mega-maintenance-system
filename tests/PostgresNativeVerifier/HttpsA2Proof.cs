using System.Data;
using System.Security.Cryptography;
using MegaMaintenance.Api.Authorization.Proof;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Authorization.Proof;
using Microsoft.AspNetCore.Http;
using Npgsql;

namespace PostgresNativeVerifier;

// This coordinator is only constructed by the isolated HTTPS test host.
internal sealed class HttpsA2Proof(NpgsqlDataSource executor, ScratchKey key, Func<CancellationToken, Task> beforeVerify)
{
    private static readonly InventoryProofOperation Operation = InventoryProofOperation.Read(InventoryProofOperationCode.CustomerCurrent);
    private const InventoryReadKind Kind = InventoryReadKind.List;
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);

    internal async Task<bool> TryVerifyAsync(HttpContext http,
        Func<NpgsqlConnection, NpgsqlTransaction, ProofAttempt, byte[], CancellationToken, Task<bool>>? complete = null,
        CancellationToken outerCancellation = default)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, outerCancellation);
        deadline.CancelAfter(Budget);
        var cancellation = deadline.Token;
        var scope = VerifierFixture.CustomerScope;
        var request = new InventoryProofRequest(new());
        var issuance = InventoryProofIssuance.TryBegin(http, Operation, Kind, scope, request, TimeProvider.System);
        if (issuance is null)
            return false;

        try
        {
            var payload = InventoryProofPayloadCodec.Encode(request, Operation, Kind, scope);
            await using var connection = await executor.OpenConnectionAsync(cancellation);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellation);
            var attempt = await OpenChallengeAsync(connection, transaction, payload, cancellation);
            if (attempt is null || !MatchesKey(attempt.Fields.Domain))
                return false;

            var unsigned = issuance.TryEncode(http, request, attempt.Fields.Domain, attempt.Fields.Challenge, cancellation);
            if (unsigned is null || !unsigned.Payload.AsSpan().SequenceEqual(payload)
                || !unsigned.Body.AsSpan().SequenceEqual(InventoryProofEnvelopeCodec.EncodeBody(attempt.Fields)))
                return false;

            var bodyLength = InventoryProofEnvelopeCodec.BodyLength;
            var wire = new byte[bodyLength + InventoryProofEnvelopeCodec.TagLength];
            try
            {
                unsigned.Body.AsSpan().CopyTo(wire);
                HMACSHA256.HashData(key.Bytes, wire.AsSpan(0, bodyLength), wire.AsSpan(bodyLength));
                // The fixture uses this seam for cancellation and live A2 changes after challenge issuance.
                await beforeVerify(cancellation);
                if (complete is not null)
                    return await complete(connection, transaction, attempt, wire, cancellation);

                var accepted = await VerifyAsync(connection, transaction, wire, payload, cancellation);
                if (accepted && await VerifyAsync(connection, transaction, wire, payload, cancellation))
                    throw new TestFailure("The same verified HTTPS proof was accepted twice.");

                await transaction.RollbackAsync(cancellation);
                return accepted;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(wire);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return false;
        }
    }

    private bool MatchesKey(InventoryProofDomain domain) =>
        (domain.KeyId, domain.Audience, domain.DatabaseEpoch) == (key.Id, key.Audience, key.Epoch);

    private static async Task<ProofAttempt?> OpenChallengeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        byte[] payload, CancellationToken cancellation)
    {
        await using var command = VerifierFixture.Command(connection, "SELECT * FROM c3a2b_api.open_challenge($1, $2, $3)",
            transaction, (short)Operation.Code, (short)Kind, payload);
        await using var row = await command.ExecuteReaderAsync(cancellation);
        if (!await row.ReadAsync(cancellation))
            return null;
        var attempt = VerifierFixture.ReadCurrentChallenge(row, Operation, Kind, payload);
        Checks.Require(!await row.ReadAsync(cancellation), "The challenge returned more than one row.");
        return attempt;
    }

    private static async Task<bool> VerifyAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        byte[] wire, byte[] payload, CancellationToken cancellation)
    {
        await using var command = VerifierFixture.Command(connection, "SELECT c3a3b_api.verify_a2_and_consume($1, $2)",
            transaction, wire, payload);
        return Equals(true, await command.ExecuteScalarAsync(cancellation));
    }
}
