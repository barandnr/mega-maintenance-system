using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaMaintenance.Domain.Assets;

namespace MegaMaintenance.Api.Terminals;

internal static class PilotEquipmentRequest
{
    private const int MaxBodyBytes = 4096;
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<SerialNumberPresence>(allowIntegerValues: false) }
    };

    internal static bool IsLocalHttps(HttpContext context) =>
        context.Request.IsHttps && context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);

    internal static async Task<T?> ReadAsync<T>(HttpRequest request, CancellationToken cancellationToken) where T : class
    {
        if (!request.HasJsonContentType() || request.ContentLength > MaxBodyBytes)
            return null;

        var bytes = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        if (length > MaxBodyBytes)
            return null;

        try { return JsonSerializer.Deserialize<T>(bytes.AsSpan(0, length), RequestJson); }
        catch (JsonException) { return null; }
    }
}
