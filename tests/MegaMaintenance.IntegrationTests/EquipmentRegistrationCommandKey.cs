using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using MegaMaintenance.Application.Authorization;

namespace MegaMaintenance.IntegrationTests;

internal static class EquipmentRegistrationCommandKey
{
    private const string Version = "v1";
    private const int NonceLength = 64;
    private static readonly SearchValues<char> NonceCharacters = SearchValues.Create("0123456789ABCDEF");

    internal static string Create(OperationKey operation, Guid terminalId, Guid locationId, string? nonce = null)
    {
        nonce ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(NonceLength / 2));
        if (!operation.IsValid || !IsNonce(nonce))
            throw new ArgumentException("A canonical command key requires a valid operation and a 256-bit uppercase hexadecimal nonce.");
        return ScopePrefix(operation, terminalId, locationId) + nonce;
    }

    internal static string? DigestForScope(string? key, OperationKey operation, Guid terminalId, Guid locationId)
    {
        if (key is null || !operation.IsValid)
            return null;
        var prefix = ScopePrefix(operation, terminalId, locationId);
        if (key.Length != prefix.Length + NonceLength || !key.StartsWith(prefix, StringComparison.Ordinal)
            || !IsNonce(key.AsSpan(prefix.Length)))
            return null;

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    private static string ScopePrefix(OperationKey operation, Guid terminalId, Guid locationId) =>
        $"{Version}:{operation.Value}:{terminalId:N}:{locationId:N}:";

    private static bool IsNonce(ReadOnlySpan<char> nonce) =>
        nonce.Length == NonceLength && nonce.IndexOfAnyExcept(NonceCharacters) < 0;
}
