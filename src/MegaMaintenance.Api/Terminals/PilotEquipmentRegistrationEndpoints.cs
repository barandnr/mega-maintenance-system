using System.Buffers;
using System.Data;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Domain.Assets;
using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.Api.Terminals;

internal static partial class PilotEquipmentRegistrationEndpoints
{
    private const string Operation = "personnel.asset.create-and-install";
    private const int MaxBodyBytes = 4096;
    private const int NonceLength = 64;
    private static readonly SearchValues<char> NonceCharacters = SearchValues.Create("0123456789ABCDEF");
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<SerialNumberPresence>(allowIntegerValues: false) }
    };

    internal static void Map(IEndpointRouteBuilder app, RouteGroupBuilder terminals, string connectionString, ILogger logger)
    {
        app.MapGet("/api/equipment-registration/locations", (HttpContext context, CancellationToken cancellationToken) =>
            ReadLocationsAsync(context, connectionString, logger, cancellationToken))
            .RequireAuthorization("SessionOnly");

        terminals.MapPost("/locations/{locationId:guid}/equipment",
            (Guid terminalId, Guid locationId, HttpContext context, IAntiforgery antiforgery, CancellationToken cancellationToken) =>
                RegisterAsync(terminalId, locationId, context, antiforgery, connectionString, logger, cancellationToken));
    }

    private static async Task<IResult> ReadLocationsAsync(HttpContext context, string connectionString,
        ILogger logger, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsLocalHttps(context))
            return Results.NotFound();
        if (SessionCookieEvents.GetTrustedActor(context) is not { } actor)
            return Results.Unauthorized();

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await using var limits = new NpgsqlCommand("SET LOCAL lock_timeout = '3s'; SET LOCAL statement_timeout = '5s'",
                connection, transaction);
            await limits.ExecuteNonQueryAsync(cancellationToken);

            await using var command = new NpgsqlCommand("""
                SELECT terminal_id, terminal_name, location_id, location_name
                FROM mvp_equipment_registration.available_locations($1,$2)
                """, connection, transaction);
            command.Parameters.AddWithValue(actor.AccountId);
            command.Parameters.AddWithValue(actor.SessionId);

            var locations = new List<RegistrationLocation>();
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                    locations.Add(new(new(reader.GetGuid(0), reader.GetString(1)), new(reader.GetGuid(2), reader.GetString(3))));
            }

            await transaction.CommitAsync(cancellationToken);
            return Results.Json(locations);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return Results.Unauthorized();
        }
        catch (PostgresException error)
        {
            RegistrationUnavailable(logger, error.SqlState);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            RegistrationUnavailable(logger, error.GetType().Name);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static async Task<IResult> RegisterAsync(Guid terminalId, Guid locationId, HttpContext context,
        IAntiforgery antiforgery, string connectionString, ILogger logger, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!IsLocalHttps(context))
            return Results.NotFound();
        if (SessionCookieEvents.GetTrustedActor(context) is not { } actor)
            return Results.Unauthorized();

        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }

        var header = context.Request.Headers["Idempotency-Key"];
        if (header.Count != 1 || header[0] is not { } key || !IsScopedKey(key, terminalId, locationId))
            return Results.BadRequest();

        var request = await ReadRequestAsync(context.Request, cancellationToken);
        if (request?.DisplayName is null || request.SerialNumberPresence is not { } serialPresence)
            return Results.BadRequest();

        PhysicalAsset asset;
        try
        {
            asset = PhysicalAsset.Create(Guid.NewGuid(), request.DisplayName, request.Manufacturer, request.Model,
                request.SerialNumber, serialPresence, TimeProvider.System);
        }
        catch (ArgumentException) { return Results.BadRequest(); }

        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await using var limits = new NpgsqlCommand("SET LOCAL lock_timeout = '3s'; SET LOCAL statement_timeout = '5s'",
                connection, transaction);
            await limits.ExecuteNonQueryAsync(cancellationToken);

            await using var command = new NpgsqlCommand("""
                SELECT created, registered_asset_id, registered_installation_id
                FROM mvp_equipment_registration.register($1,$2,$3,$4,$5,$6,$7,$8,$9,$10,$11,$12)
                """, connection, transaction);
            command.Parameters.AddWithValue(actor.AccountId);
            command.Parameters.AddWithValue(actor.SessionId);
            command.Parameters.AddWithValue(terminalId);
            command.Parameters.AddWithValue(locationId);
            command.Parameters.AddWithValue(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            command.Parameters.AddWithValue(PayloadDigest(terminalId, locationId, asset));
            command.Parameters.AddWithValue(asset.Id);
            command.Parameters.AddWithValue(asset.DisplayName);
            AddOptionalText(command, asset.Manufacturer);
            AddOptionalText(command, asset.Model);
            AddOptionalText(command, asset.SerialNumber);
            command.Parameters.AddWithValue((short)asset.SerialNumberPresence);

            RegistrationResult result;
            bool created;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                if (!await reader.ReadAsync(cancellationToken))
                    return Results.NotFound();

                created = reader.GetBoolean(0);
                result = new(reader.GetGuid(1), reader.GetGuid(2));
            }

            await transaction.CommitAsync(cancellationToken);
            return Results.Json(result, statusCode: created ? StatusCodes.Status201Created : StatusCodes.Status200OK);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return Results.Unauthorized();
        }
        catch (PostgresException error) when (error.ConstraintName == "pilot_equipment_idempotency_conflict")
        {
            return Results.Conflict();
        }
        catch (PostgresException error)
        {
            RegistrationUnavailable(logger, error.SqlState);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            RegistrationUnavailable(logger, error.GetType().Name);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    private static bool IsLocalHttps(HttpContext context) =>
        context.Request.IsHttps && context.Connection.RemoteIpAddress is { } address && IPAddress.IsLoopback(address);

    private static bool IsScopedKey(string key, Guid terminalId, Guid locationId)
    {
        var prefix = $"v1:{Operation}:{terminalId:N}:{locationId:N}:";
        return key.Length == prefix.Length + NonceLength && key.StartsWith(prefix, StringComparison.Ordinal)
            && key.AsSpan(prefix.Length).IndexOfAnyExcept(NonceCharacters) < 0;
    }

    private static async Task<RegistrationRequest?> ReadRequestAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasJsonContentType() || request.ContentLength > MaxBodyBytes)
            return null;

        var bytes = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, cancellationToken);
        if (length > MaxBodyBytes)
            return null;

        try { return JsonSerializer.Deserialize<RegistrationRequest>(bytes.AsSpan(0, length), RequestJson); }
        catch (JsonException) { return null; }
    }

    private static byte[] PayloadDigest(Guid terminalId, Guid locationId, PhysicalAsset asset)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, new UTF8Encoding(false, true), leaveOpen: true);
        writer.Write(1);
        writer.Write(Operation);
        writer.Write(terminalId.ToByteArray(bigEndian: true));
        writer.Write(locationId.ToByteArray(bigEndian: true));
        writer.Write(asset.DisplayName);
        WriteOptional(writer, asset.Manufacturer);
        WriteOptional(writer, asset.Model);
        writer.Write((int)asset.SerialNumberPresence);
        WriteOptional(writer, asset.SerialNumber);
        writer.Flush();
        return SHA256.HashData(stream.GetBuffer().AsSpan(0, checked((int)stream.Length)));
    }

    private static void WriteOptional(BinaryWriter writer, string? value)
    {
        writer.Write(value is not null);
        if (value is not null)
            writer.Write(value);
    }

    private static void AddOptionalText(NpgsqlCommand command, string? value) =>
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = (object?)value ?? DBNull.Value });

    [LoggerMessage(EventId = 102, Level = LogLevel.Warning, Message = "Pilot equipment registration unavailable ({FailureCode}).")]
    private static partial void RegistrationUnavailable(ILogger logger, string failureCode);

    private sealed record RegistrationRequest(string? DisplayName, string? Manufacturer, string? Model,
        string? SerialNumber, SerialNumberPresence? SerialNumberPresence);

    private sealed record RegistrationResult(Guid AssetId, Guid InstallationId);

    private sealed record RegistrationLocation(RegistrationScope Terminal, RegistrationScope Location);

    private sealed record RegistrationScope(Guid Id, string DisplayName);
}
