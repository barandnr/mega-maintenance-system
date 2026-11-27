using System.Security.Cryptography;
using Npgsql;

namespace PostgresNativeVerifier;

internal sealed class ScratchCredentials : IDisposable
{
    private static readonly string[] LoginRoles =
        [VerifierFixture.Executor, VerifierFixture.History, VerifierFixture.Lifecycle, VerifierFixture.Observer, VerifierFixture.General];
    private readonly Dictionary<string, string> passwords = LoginRoles.ToDictionary(static role => role,
        static _ => NewPassword(), StringComparer.Ordinal);
    private readonly List<ScratchKey> keys = [];

    internal string Password(string role) => passwords[role];

    internal ScratchKey NewKey(Guid audience)
    {
        var key = new ScratchKey(Guid.NewGuid(), audience, Guid.NewGuid(), RandomNumberGenerator.GetBytes(32));
        keys.Add(key);
        return key;
    }

    internal void VerifyCleanLog(string log)
    {
        for (var index = 0; index < keys.Count; index += 2)
            Checks.LogContainsNoKey(log, keys[index].Bytes, keys[Math.Min(index + 1, keys.Count - 1)].Bytes);
    }

    internal void InstallLogins(NpgsqlConnection admin, NpgsqlTransaction transaction)
    {
        const string restrictions = "NOINHERIT NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS";
        VerifierFixture.Execute(admin, $"""
            ALTER DEFAULT PRIVILEGES REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            CREATE ROLE c3a2b_owner NOLOGIN {restrictions};
            ALTER DEFAULT PRIVILEGES FOR ROLE c3a2b_owner REVOKE EXECUTE ON FUNCTIONS FROM PUBLIC;
            CREATE FUNCTION pg_temp.install_scram(login_name text, verifier text) RETURNS void
                LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog AS $setup$
                BEGIN
                    EXECUTE pg_catalog.format('ALTER ROLE %I PASSWORD %L', login_name, verifier);
                END;
                $setup$;
            REVOKE EXECUTE ON FUNCTION pg_temp.install_scram(text, text) FROM PUBLIC;
            """, transaction);
        foreach (var (role, password) in passwords)
        {
            VerifierFixture.Execute(admin, $"CREATE ROLE {role} LOGIN {restrictions}", transaction);
            VerifierFixture.Scalar(admin, "SELECT pg_temp.install_scram($1, $2)", transaction, role, ScramVerifier(password));
        }
        VerifierFixture.Execute(admin, "DROP FUNCTION pg_temp.install_scram(text, text)", transaction);
    }

    private static string NewPassword()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        try { return Convert.ToHexString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private static string ScramVerifier(string password)
    {
        const int iterations = 4096;
        var salt = RandomNumberGenerator.GetBytes(16);
        var salted = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, 32);
        var client = HMACSHA256.HashData(salted, "Client Key"u8);
        var stored = SHA256.HashData(client);
        var server = HMACSHA256.HashData(salted, "Server Key"u8);
        try
        {
            return FormattableString.Invariant(
                $"SCRAM-SHA-256${iterations}:{Convert.ToBase64String(salt)}${Convert.ToBase64String(stored)}:{Convert.ToBase64String(server)}");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(salted);
            CryptographicOperations.ZeroMemory(client);
            CryptographicOperations.ZeroMemory(stored);
            CryptographicOperations.ZeroMemory(server);
        }
    }

    public void Dispose()
    {
        foreach (var key in keys)
            CryptographicOperations.ZeroMemory(key.Bytes);
        passwords.Clear();
    }
}

internal sealed record ScratchKey(Guid Id, Guid Audience, Guid Epoch, byte[] Bytes);
