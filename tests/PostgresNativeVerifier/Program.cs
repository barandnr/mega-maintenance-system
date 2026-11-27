using System.Globalization;
using Npgsql;

namespace PostgresNativeVerifier;

internal static class Program
{
    private static async Task<int> Main(string[] arguments)
    {
        var stage = "scratch cluster attestation";
        try
        {
            var includeHttpsA2 = arguments.Length == 5 && arguments[4] == "--https-a2";
            Checks.Require((arguments.Length == 4 || includeHttpsA2) && Console.IsInputRedirected, "Launch through Run-Spike.ps1.");
            Checks.Require(Guid.TryParseExact(arguments[2], "N", out var runId) && runId != Guid.Empty,
                "Invalid isolated run identity.");
            Checks.Require(int.TryParse(arguments[3], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && port is > 1024 and <= 65535, "Invalid isolated port.");
            var password = Console.ReadLine();
            Checks.Require(password?.Length == 64 && password.All(Uri.IsHexDigit), "Invalid bootstrap SCRAM credential.");
            var primary = new ScratchCluster(arguments[0], arguments[1], runId, port, password!);
            primary.CreateDatabase();
            Console.WriteLine("PASS PostgreSQL 18.7 scratch PID, data directory, SCRAM, loopback and logging controls");

            using var credentials = new ScratchCredentials();
            var first = credentials.NewKey(Guid.NewGuid());
            RetainedProof oldProof;
            ScratchKey current;
            using (var fixture = new VerifierFixture(primary, credentials))
            {
                stage = "fixture installation";
                fixture.Install(first);
                stage = "native runtime binding";
                fixture.VerifyRuntimeModules();
                Console.WriteLine("PASS scratch DLL loaded inside PostgreSQL with distribution libcrypto");
                stage = "native, HMAC, payload and replay cases";
                var cases = VerifierCases.Run(fixture);
                Console.WriteLine($"PASS native, HMAC, payload and replay matrix ({cases} cases)");
                stage = "SCRAM ACL manifest";
                var acl = VerifierAcl.Verify(fixture);
                Console.WriteLine($"PASS exact ACL manifest and restrictive login boundaries ({acl} cases)");
                stage = "key, actor and emergency lifecycle";
                var lifecycle = LifecycleCases.KeyAndActorState(fixture, credentials, first);
                Console.WriteLine($"PASS key, actor, epoch and emergency fence matrix ({lifecycle} cases)");
                current = fixture.ActiveKey ?? throw new TestFailure("The post-rotation fixture has no key.");
                oldProof = LifecycleCases.Snapshot(fixture);
            }

            stage = "same-port PostgreSQL restart";
            primary.Stop();
            primary.Start();
            using (var fixture = new VerifierFixture(primary, credentials))
            {
                current = LifecycleCases.VerifyColdFence(fixture, credentials, current, oldProof);
                oldProof = LifecycleCases.Snapshot(fixture);
            }
            Console.WriteLine("PASS same-port restart rejects prior proof and requires fresh epoch/key");

            stage = "stopped-source cold PostgreSQL clone";
            primary.Stop();
            var clone = primary.ColdClone();
            clone.Start();
            using (var fixture = new VerifierFixture(clone, credentials))
            {
                fixture.VerifyRuntimeModules();
                var cloneKey = LifecycleCases.VerifyColdFence(fixture, credentials, current, oldProof);
                Console.WriteLine("PASS cold clone on separate port is fenced until fresh epoch/key");
                if (includeHttpsA2)
                {
                    stage = "real HTTPS A2 and native UOW";
                    var authConnection = clone.ConnectionSettings(clone.Database, VerifierFixture.General,
                        credentials.Password(VerifierFixture.General)).ConnectionString;
                    var cases = await HttpsA2Cases.RunAsync(fixture, authConnection, cloneKey);
                    Console.WriteLine($"PASS real HTTPS A2 and native UOW ({cases} cases)");
                }
            }
            clone.Stop();

            stage = "scratch log audit";
            credentials.VerifyCleanLog(primary.Log);
            credentials.VerifyCleanLog(clone.Log);
            Console.WriteLine("PASS no runtime HMAC key representation in primary or clone logs");
            return 0;
        }
        catch (TestFailure failure)
        {
            Console.Error.WriteLine($"FAIL {stage}: {failure.Message}");
            return 1;
        }
        catch (PostgresException failure)
        {
            Console.Error.WriteLine($"FAIL {stage}: SQLSTATE {failure.SqlState}. Provider details suppressed.");
            return 1;
        }
        catch (Exception failure)
        {
            Console.Error.WriteLine($"FAIL {stage}: {failure.GetType().Name}. Provider details suppressed.");
            return 1;
        }
    }
}
