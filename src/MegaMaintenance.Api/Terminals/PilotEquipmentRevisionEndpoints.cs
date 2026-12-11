using System.Data;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Domain.Assets;
using Microsoft.AspNetCore.Antiforgery;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.Api.Terminals;

internal static partial class PilotEquipmentRevisionEndpoints
{
    internal static void Map(RouteGroupBuilder terminals, string connectionString, ILogger logger)
    {
        terminals.MapPut("/equipment/{assetId:guid}/revision",
            (Guid terminalId, Guid assetId, HttpContext context, IAntiforgery antiforgery, CancellationToken cancellationToken) =>
                ReviseAsync(terminalId, assetId, context, antiforgery, connectionString, logger, cancellationToken));
    }

    private static async Task<IResult> ReviseAsync(Guid terminalId, Guid assetId, HttpContext context,
        IAntiforgery antiforgery, string connectionString, ILogger logger, CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!PilotEquipmentRequest.IsLocalHttps(context))
            return Results.NotFound();
        if (SessionCookieEvents.GetTrustedActor(context) is not { } actor)
            return Results.Unauthorized();

        try { await antiforgery.ValidateRequestAsync(context); }
        catch (AntiforgeryValidationException) { return Results.BadRequest(); }

        var request = await PilotEquipmentRequest.ReadAsync<RevisionRequest>(context.Request, cancellationToken);
        if (terminalId == Guid.Empty || request?.DisplayName is null || request.SerialNumberPresence is not { } serialPresence
            || request.ExpectedRevision is not { } expectedRevision || expectedRevision < 0)
            return Results.BadRequest();

        PhysicalAsset fields;
        try
        {
            fields = PhysicalAsset.Create(assetId, request.DisplayName, request.Manufacturer, request.Model,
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
                SELECT mvp_equipment_revision.revise($1,$2,$3,$4,$5,$6,$7,$8,$9,$10)
                """, connection, transaction);
            command.Parameters.AddWithValue(actor.AccountId);
            command.Parameters.AddWithValue(actor.SessionId);
            command.Parameters.AddWithValue(terminalId);
            command.Parameters.AddWithValue(assetId);
            command.Parameters.AddWithValue(expectedRevision);
            command.Parameters.AddWithValue(fields.DisplayName);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)fields.Manufacturer ?? DBNull.Value);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)fields.Model ?? DBNull.Value);
            command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)fields.SerialNumber ?? DBNull.Value);
            command.Parameters.AddWithValue((short)fields.SerialNumberPresence);

            if (await command.ExecuteScalarAsync(cancellationToken) is not short result || result is < 0 or > 2)
            {
                RevisionUnavailable(logger, "UnexpectedResult");
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
            }
            if (result == 0)
                return Results.NotFound();
            if (result == 2)
                return Results.Conflict();

            await using var evidence = new NpgsqlCommand("SET CONSTRAINTS ALL IMMEDIATE", connection, transaction);
            await evidence.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.NoContent();
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return Results.Unauthorized();
        }
        catch (PostgresException error)
        {
            RevisionUnavailable(logger, error.SqlState);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception error) when (error is NpgsqlException or TimeoutException)
        {
            RevisionUnavailable(logger, error.GetType().Name);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    [LoggerMessage(EventId = 103, Level = LogLevel.Warning, Message = "Pilot equipment revision unavailable ({FailureCode}).")]
    private static partial void RevisionUnavailable(ILogger logger, string failureCode);

    private sealed record RevisionRequest(int? ExpectedRevision, string? DisplayName, string? Manufacturer, string? Model,
        string? SerialNumber, SerialNumberPresence? SerialNumberPresence);
}
