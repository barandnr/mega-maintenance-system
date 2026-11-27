using Npgsql;

namespace PostgresNativeVerifier;

internal sealed record RetainedProof(byte[] Wire, byte[] Payload);

internal static class LifecycleCases
{
    internal static int KeyAndActorState(VerifierFixture fixture, ScratchCredentials credentials, ScratchKey initial)
    {
        var stateChanges = new (string Label, string Reject, string Restore, object Parameter)[]
        {
            ("disabled key", "UPDATE c3a2b_private.keys SET status = 'disabled' WHERE key_id = $1",
                "UPDATE c3a2b_private.keys SET status = 'active' WHERE key_id = $1", initial.Id),
            ("retired key", "UPDATE c3a2b_private.keys SET status = 'retired' WHERE key_id = $1",
                "UPDATE c3a2b_private.keys SET status = 'active' WHERE key_id = $1", initial.Id),
            ("expired key", "UPDATE c3a2b_private.keys SET expires_at = pg_catalog.clock_timestamp() - interval '1 second' WHERE key_id = $1",
                "UPDATE c3a2b_private.keys SET expires_at = pg_catalog.clock_timestamp() + interval '1 hour' WHERE key_id = $1", initial.Id),
            ("not-yet-valid key", "UPDATE c3a2b_private.keys SET not_before = pg_catalog.clock_timestamp() + interval '1 minute' WHERE key_id = $1",
                "UPDATE c3a2b_private.keys SET not_before = pg_catalog.clock_timestamp() - interval '1 minute' WHERE key_id = $1", initial.Id),
            ("revoked actor", "UPDATE c3a2b_private.actor_sessions SET active = false WHERE login_role = $1::name",
                "UPDATE c3a2b_private.actor_sessions SET active = true WHERE login_role = $1::name", VerifierFixture.Executor),
            ("expired actor", "UPDATE c3a2b_private.actor_sessions SET expires_at = pg_catalog.clock_timestamp() - interval '1 second' WHERE login_role = $1::name",
                "UPDATE c3a2b_private.actor_sessions SET expires_at = pg_catalog.clock_timestamp() + interval '1 hour' WHERE login_role = $1::name", VerifierFixture.Executor),
            ("changed session", "UPDATE c3a2b_private.actor_sessions SET session_id = pg_catalog.gen_random_uuid() WHERE login_role = $1::name",
                string.Empty, VerifierFixture.Executor)
        };
        foreach (var (label, reject, restore, parameter) in stateChanges)
        {
            using (var executor = fixture.Open())
            using (var transaction = executor.BeginTransaction())
            {
                var attempt = RequireChallenge(fixture, executor, transaction);
                var wire = fixture.Seal(attempt);
                Checks.Require(VerifierFixture.Execute(fixture.Admin, reject, null, parameter) == 1,
                    $"Could not arrange {label}.");
                Checks.Require(!VerifierFixture.Verify(executor, transaction, wire, attempt.Payload),
                    $"A proof survived {label}.");
                transaction.Rollback();
            }
            if (restore.Length != 0)
                VerifierFixture.Execute(fixture.Admin, restore, null, parameter);
            RequireFreshAcceptance(fixture);
        }

        using (var executor = fixture.Open())
        using (var transaction = executor.BeginTransaction())
        {
            var attempt = RequireChallenge(fixture, executor, transaction);
            var proof = fixture.Seal(attempt);
            var badTag = (byte[])proof.Clone();
            badTag[^1] ^= 1;
            Checks.Require(!VerifierFixture.Verify(executor, transaction, badTag, attempt.Payload), "An invalid tag was accepted.");
            using (var lifecycle = fixture.Open(VerifierFixture.Lifecycle))
            using (var fence = lifecycle.BeginTransaction())
            {
                VerifierFixture.Execute(lifecycle, "SET LOCAL lock_timeout = '750ms'", fence);
                Checks.Require(Equals(true, VerifierFixture.Scalar(lifecycle, "SELECT c3a2b_api.fence()", fence)),
                    "An invalid proof prevented the independent emergency fence.");
                fence.Commit();
            }
            Checks.Require(!VerifierFixture.Verify(executor, transaction, proof, attempt.Payload),
                "Fence did not deny the still-connected proof.");
            transaction.Rollback();
        }
        RequireClosed(fixture);
        var wrongAudience = credentials.NewKey(Guid.NewGuid());
        fixture.AddKey(wrongAudience);
        Checks.Require(!fixture.Activate(wrongAudience), "Wrong-environment key reactivated the verifier.");
        Checks.Require(!fixture.Activate(initial), "Existing epoch and key were allowed to reactivate the fence.");
        var next = credentials.NewKey(initial.Audience);
        fixture.AddKey(next);
        Checks.Require(fixture.Activate(next), "Fresh epoch and matching key did not reactivate the scratch verifier.");
        Checks.Require(fixture.IsReady(), "Observer failed to see the new active generation.");
        RequireFreshAcceptance(fixture);
        Checks.Require(fixture.Fence(), "The history probe requires a fenced verifier.");
        Checks.Require(!fixture.Activate(initial), "A previously activated epoch and key were accepted from history.");
        var priorEpochNewKey = credentials.NewKey(initial.Audience) with { Epoch = initial.Epoch };
        fixture.AddKey(priorEpochNewKey);
        Checks.Require(!fixture.Activate(priorEpochNewKey), "A fresh key reused a previously activated epoch.");
        var priorKeyNewEpoch = initial with { Epoch = Guid.NewGuid() };
        VerifierFixture.Execute(fixture.Admin, "UPDATE c3a2b_private.keys SET epoch = $1 WHERE key_id = $2",
            null, priorKeyNewEpoch.Epoch, priorKeyNewEpoch.Id);
        Checks.Require(!fixture.Activate(priorKeyNewEpoch), "A fixture-rebound key reused a previously activated key ID.");
        var fresh = credentials.NewKey(initial.Audience);
        fixture.AddKey(fresh);
        Checks.Require(fixture.Activate(fresh), "A fresh generation could not reopen the history fence.");
        RequireFreshAcceptance(fixture);
        return stateChanges.Length + 12;
    }

    internal static RetainedProof Snapshot(VerifierFixture fixture)
    {
        using var executor = fixture.Open();
        using var transaction = executor.BeginTransaction();
        var attempt = RequireChallenge(fixture, executor, transaction);
        var wire = fixture.Seal(attempt);
        transaction.Rollback();
        return new RetainedProof(wire, attempt.Payload);
    }

    internal static ScratchKey VerifyColdFence(VerifierFixture fixture, ScratchCredentials credentials, ScratchKey prior,
        RetainedProof retained)
    {
        RequireClosed(fixture);
        ExpectRejected(fixture, retained);
        Checks.Require(!fixture.Activate(prior), "A copied or stale epoch was reactivated.");
        var key = credentials.NewKey(prior.Audience);
        fixture.AddKey(key);
        Checks.Require(fixture.Activate(key) && fixture.IsReady(), "A fresh scratch epoch did not reopen the verifier.");
        ExpectRejected(fixture, retained);
        RequireFreshAcceptance(fixture);
        return key;
    }

    private static void RequireClosed(VerifierFixture fixture)
    {
        Checks.Require(!fixture.IsReady(), "Observer saw a fenced gate as ready.");
        using var executor = fixture.Open();
        using var transaction = executor.BeginTransaction();
        Checks.Require(fixture.Challenge(executor, transaction) is null, "A fenced instance issued a challenge.");
    }

    private static void ExpectRejected(VerifierFixture fixture, RetainedProof retained)
    {
        using var executor = fixture.Open();
        using var transaction = executor.BeginTransaction();
        Checks.Require(!VerifierFixture.Verify(executor, transaction, retained.Wire, retained.Payload),
            "A retained envelope crossed the cold-instance boundary.");
    }

    private static void RequireFreshAcceptance(VerifierFixture fixture)
    {
        using var executor = fixture.Open();
        using var transaction = executor.BeginTransaction();
        var attempt = RequireChallenge(fixture, executor, transaction);
        Checks.Require(VerifierFixture.Verify(executor, transaction, fixture.Seal(attempt), attempt.Payload),
            "A fresh verifier control failed.");
        transaction.Commit();
    }

    private static ProofAttempt RequireChallenge(VerifierFixture fixture, NpgsqlConnection executor, NpgsqlTransaction transaction) =>
        fixture.Challenge(executor, transaction) ?? throw new TestFailure("Expected a live isolated challenge.");
}
