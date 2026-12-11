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
            ReadAsync(context, settings.ConnectionString, app.Logger, ReadKind.Terminals, cancellationToken: cancellationToken))
            .RequireAuthorization("SessionOnly");

        var terminals = app.MapGroup("/api/terminals/{terminalId:guid}").RequireAuthorization("SessionOnly");
        var islands = terminals.MapGroup("/filling-islands");
        var revisionsEnabled = app.Configuration.GetValue<bool>("Pilot:EquipmentRevisionEnabled");
        var equipmentRead = revisionsEnabled ? ReadKind.EquipmentWithRevisions : ReadKind.Equipment;
        islands.MapGet("", (Guid terminalId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, ReadKind.FillingIslands, terminalId, cancellationToken: cancellationToken));
        islands.MapGet("/{islandId:guid}", (Guid terminalId, Guid islandId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, ReadKind.FillingIslands, terminalId, islandId, cancellationToken: cancellationToken));
        terminals.MapGet("/equipment", (Guid terminalId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, equipmentRead, terminalId, cancellationToken: cancellationToken));
        terminals.MapGet("/equipment/{assetId:guid}", (Guid terminalId, Guid assetId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, equipmentRead, terminalId, assetId: assetId, cancellationToken: cancellationToken));
        islands.MapGet("/{islandId:guid}/equipment", (Guid terminalId, Guid islandId, HttpContext context, CancellationToken cancellationToken) =>
            ReadAsync(context, settings.ConnectionString, app.Logger, equipmentRead, terminalId, islandId, cancellationToken: cancellationToken));
        islands.MapGet("/{islandId:guid}/equipment/{assetId:guid}",
            (Guid terminalId, Guid islandId, Guid assetId, HttpContext context, CancellationToken cancellationToken) =>
                ReadAsync(context, settings.ConnectionString, app.Logger, equipmentRead, terminalId, islandId, assetId, cancellationToken));

        if (app.Configuration.GetValue<bool>("Pilot:EquipmentRegistrationEnabled"))
            PilotEquipmentRegistrationEndpoints.Map(app, terminals, settings.ConnectionString, app.Logger);
        if (revisionsEnabled)
            PilotEquipmentRevisionEndpoints.Map(terminals, settings.ConnectionString, app.Logger);
    }

    private enum ReadKind { Terminals, FillingIslands, Equipment, EquipmentWithRevisions }

    private static async Task<IResult> ReadAsync(HttpContext context, string connectionString, ILogger logger,
        ReadKind kind, Guid? terminalId = null, Guid? islandId = null, Guid? assetId = null,
        CancellationToken cancellationToken = default)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address)
            || (kind == ReadKind.EquipmentWithRevisions && !context.Request.IsHttps))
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

            var sql = kind switch
            {
                ReadKind.Terminals => "SELECT mvp_terminal_read.list_terminals($1, $2)::text",
                ReadKind.FillingIslands => "SELECT mvp_terminal_read.read_filling_islands($1, $2, $3, $4)::text",
                ReadKind.Equipment => "SELECT mvp_terminal_read.read_equipment($1, $2, $3, $4, $5)::text",
                ReadKind.EquipmentWithRevisions => "SELECT mvp_equipment_revision.read_equipment($1, $2, $3, $4, $5)::text",
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            await using var query = new NpgsqlCommand(sql, connection, transaction);
            query.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = actor.AccountId });
            query.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = actor.SessionId });
            if (kind != ReadKind.Terminals)
            {
                query.Parameters.Add(UuidParameter(terminalId));
                query.Parameters.Add(UuidParameter(islandId));
            }

            if (kind is ReadKind.Equipment or ReadKind.EquipmentWithRevisions)
                query.Parameters.Add(UuidParameter(assetId));

            var response = await query.ExecuteScalarAsync(cancellationToken);
            if (kind != ReadKind.Terminals && response is DBNull)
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

    private static NpgsqlParameter UuidParameter(Guid? value) =>
        new() { NpgsqlDbType = NpgsqlDbType.Uuid, Value = (object?)value ?? DBNull.Value };

    [LoggerMessage(EventId = 101, Level = LogLevel.Warning, Message = "Pilot terminal read unavailable ({FailureCode}).")]
    private static partial void ReadUnavailable(ILogger logger, string failureCode);
}
