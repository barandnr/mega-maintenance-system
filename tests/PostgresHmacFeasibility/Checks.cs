using System.Security.Cryptography;

namespace PostgresHmacFeasibility;

internal sealed class TestFailure(string message) : Exception(message);

internal static class Checks
{
    internal static void Require(bool success, string label)
    {
        if (!success)
            throw new TestFailure(label);
    }

    internal static void FormatRejected(Action action, string label)
    {
        try
        {
            action();
        }
        catch (FormatException)
        {
            return;
        }
        throw new TestFailure(label);
    }

    internal static void LogContainsNoKey(string log, byte[] key, byte[] wrongKey)
    {
        using var stream = File.Open(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Require(stream.Length <= 1_048_576, "Unexpected PostgreSQL log size.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var contents = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        try
        {
            Require(NoKeyRepresentation(contents, key) && NoKeyRepresentation(contents, wrongKey),
                "Runtime HMAC key material detected in PostgreSQL logging.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(contents);
        }
    }

    private static bool NoKeyRepresentation(ReadOnlySpan<byte> contents, byte[] key)
    {
        Span<byte> upperHex = stackalloc byte[64];
        Span<byte> lowerHex = stackalloc byte[64];
        Span<byte> base64 = stackalloc byte[44];
        try
        {
            Convert.TryToHexString(key, upperHex, out _);
            Convert.TryToHexStringLower(key, lowerHex, out _);
            var encoded = System.Buffers.Text.Base64.EncodeToUtf8(key, base64, out _, out _);
            return encoded == System.Buffers.OperationStatus.Done && contents.IndexOf(key) < 0
                && contents.IndexOf(upperHex) < 0 && contents.IndexOf(lowerHex) < 0 && contents.IndexOf(base64) < 0;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(upperHex);
            CryptographicOperations.ZeroMemory(lowerHex);
            CryptographicOperations.ZeroMemory(base64);
        }
    }
}
