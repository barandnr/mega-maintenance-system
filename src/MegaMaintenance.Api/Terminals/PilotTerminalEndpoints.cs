using System.Data;
using System.Net;
using MegaMaintenance.Api.Authentication;
using Npgsql;
using NpgsqlTypes;

namespace MegaMaintenance.Api.Terminals;

internal static partial class PilotTerminalEndpoints
{
    internal static void MapPilotTerminalList(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment() || !app.Configuration.GetValue<bool>("Pilot:TerminalListEnabled"))
            return;

        var settings = new NpgsqlConnectionStringBuilder(app.Configuration.GetConnectionString("PostgreSql"))
        {
            Timeout = 3,
            CommandTimeout = 6,
            IncludeErrorDetail = false,
            LogParameters = false
        };
        if (!string.Equals(settings.Host, "127.0.0.1", StringComparison.Ordinal) || settings.Port == 5432
            || !string.Equals(settings.Database, "mega_mvp_pilot", StringComparison.Ordinal)
            || !string.Equals(settings.Username, "mega_app_runtime", StringComparison.Ordinal))
            throw new InvalidOperationException("The terminal list requires the isolated loopback pilot database.");

        app.MapGet("/api/terminals", (HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, cancellationToken))
            .RequireAuthorization("SessionOnly");
        var islands = app.MapGroup("/api/terminals/{terminalId:guid}/filling-islands").RequireAuthorization("SessionOnly");
        islands.MapGet("", (Guid terminalId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, cancellationToken, terminalId));
        islands.MapGet("/{islandId:guid}", (Guid terminalId, Guid islandId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, cancellationToken, terminalId, islandId));
    }

    private static async Task<IResult> ReadAsync(HttpContext context, string connectionString, ILogger logger,
        CancellationToken cancellationToken, Guid? terminalId = null, Guid? islandId = null)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address))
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

            var sql = terminalId.HasValue
                ? "SELECT mvp_terminal_read.read_filling_islands($1, $2, $3, $4)::text"
                : "SELECT mvp_terminal_read.list_terminals($1, $2)::text";
            await using var query = new NpgsqlCommand(sql, connection, transaction);
            query.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = actor.AccountId });
            query.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = actor.SessionId });
            if (terminalId.HasValue)
            {
                query.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = terminalId.Value });
                query.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)islandId ?? DBNull.Value });
            }

            var response = await query.ExecuteScalarAsync(cancellationToken);
            if (terminalId.HasValue && response is DBNull)
                return Results.NotFound();
            if (response is not string payload)
                return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

            await using var evidence = new NpgsqlCommand("SET CONSTRAINTS ALL IMMEDIATE", connection, transaction);
            await evidence.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Results.Content(payload, "application/json");
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return Results.Unauthorized();
        }
        catch (PostgresException exception)
        {
            ReadUnavailable(logger, exception.SqlState);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException)
        {
            ReadUnavailable(logger, exception.GetType().Name);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
    }

    [LoggerMessage(EventId = 101, Level = LogLevel.Warning, Message = "Pilot terminal read unavailable ({FailureCode}).")]
    private static partial void ReadUnavailable(ILogger logger, string failureCode);
}
