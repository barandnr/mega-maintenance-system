using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Assets;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class CreateAndInstallPhysicalAssetHttpsTestSupport(
    CreateAndInstallPhysicalAssetTestSupport pilot, CookieContainer cookies, HttpClient browser, EquipmentHttpsControls controls)
    : IAsyncDisposable
{
    internal const string Route = "/api/terminals/{terminalId:guid}/locations/{locationId:guid}/equipment";
    internal static readonly EquipmentRegistrationRequest ValidRequest =
        new("Pilot Equipment", "Synthetic Manufacturer", "Synthetic Model", SerialNumberPresence.Provided, "PILOT-001");
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<SerialNumberPresence>(allowIntegerValues: false) }
    };
    private static readonly JsonSerializerOptions ResponseJson = new(JsonSerializerDefaults.Web);

    internal CreateAndInstallPhysicalAssetTestSupport Pilot => pilot;
    internal CookieContainer Cookies => cookies;
    internal Uri Address => pilot.Address;
    internal HttpClient Browser => browser;
    internal EquipmentHttpsControls Controls => controls;

    internal static async Task<CreateAndInstallPhysicalAssetHttpsTestSupport> CreateAsync(IdentityDatabaseFixture database,
        EquipmentHttpsControls? controls = null, bool issueGrant = true, PilotRevocationHooks? revocation = null)
    {
        controls ??= new();
        var cookies = new CookieContainer();
        var route = new EquipmentStartup(controls);
        var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database, issueGrant, additionalFilter: route,
            targetCookies: cookies, revocation: revocation);
        try
        {
            await EquipmentSessionReceipt.InstallAsync(pilot);
            route.Bind(pilot);
            return new(pilot, cookies, PilotAuthorityBootstrapTests.Browser(pilot.Address, cookies), controls);
        }
        catch
        {
            await pilot.DisposeAsync();
            throw;
        }
    }

    internal Task<string> GetCsrfAsync(HttpClient? browser = null) => PilotAuthorityBootstrapTests.TokenAsync(browser ?? Browser);
    internal Task<HttpClient> CreateOperatorBrowserAsync() => pilot.CreateOperatorBrowserAsync();
    internal static string Path(Guid terminalId, Guid locationId) => $"/api/terminals/{terminalId:D}/locations/{locationId:D}/equipment";

    internal static HttpRequestMessage NewRequest(Guid terminalId, Guid locationId, string? csrf, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, Path(terminalId, locationId))
        {
            Content = body as HttpContent ?? JsonContent.Create(body ?? ValidRequest, options: RequestJson)
        };
        if (csrf is not null) request.Headers.Add("X-CSRF-TOKEN", csrf);
        return request;
    }

    internal async Task<HttpResponseMessage> SendAsync(string? csrf, HttpClient? browser = null, Guid? terminalId = null,
        Guid? locationId = null, object? body = null, CancellationToken ct = default)
    {
        using var request = NewRequest(terminalId ?? pilot.TerminalId, locationId ?? pilot.LocationId, csrf, body);
        return await (browser ?? Browser).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    public async ValueTask DisposeAsync()
    {
        browser.Dispose();
        await pilot.DisposeAsync();
    }

    private sealed class EquipmentStartup(EquipmentHttpsControls controls) : IStartupFilter
    {
        private CreateAndInstallPhysicalAssetTestSupport? pilot;

        internal void Bind(CreateAndInstallPhysicalAssetTestSupport fixture) => pilot = fixture;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            // Setting a header here does not start the response. The auth middleware can reject before reaching the handler.
            app.Use((http, nextMiddleware) =>
            {
                if (HttpMethods.IsPost(http.Request.Method) && http.Request.Path.StartsWithSegments("/api/terminals")
                    && http.Request.Path.Value?.EndsWith("/equipment", StringComparison.OrdinalIgnoreCase) == true)
                {
                    http.Response.Headers.CacheControl = "no-store";
                    http.Response.OnStarting(() =>
                    {
                        if (http.Response.StatusCode == StatusCodes.Status201Created)
                            controls.MarkSuccessStarting();
                        return Task.CompletedTask;
                    });
                }
                return nextMiddleware(http);
            });
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapPost(Route, ExecuteAsync)
                .WithMetadata(new EquipmentHttpsOperation(CreateAndInstallPhysicalAssetTestSupport.Operation))
                .RequireAuthorization("SessionOnly"));
        };

        private async Task<IResult> ExecuteAsync(HttpContext http, Guid terminalId, Guid locationId,
            IAntiforgery antiforgery, IRecordActorContext actors)
        {
            if (!http.Request.IsHttps) return Results.BadRequest();
            if (SessionCookieEvents.GetTrustedActor(http) is not { } trusted || actors.Current is not { } actor
                || actor.AccountId != trusted.AccountId || actor.SessionId != trusted.SessionId)
                return Results.Unauthorized();
            try { await antiforgery.ValidateRequestAsync(http); }
            catch (AntiforgeryValidationException) { return Results.BadRequest(); }

            var metadata = http.GetEndpoint()?.Metadata.GetMetadata<EquipmentHttpsOperation>();
            if (metadata?.Key != CreateAndInstallPhysicalAssetTestSupport.Operation)
                return Results.StatusCode(StatusCodes.Status403Forbidden);

            var input = await ReadInputAsync(http);
            if (input is null) return Results.BadRequest();
            var fixture = pilot ?? throw new InvalidOperationException("The HTTPS equipment pilot fixture was not bound.");
            var ct = http.RequestAborted;
            try
            {
                if (controls.BeforeWrites is { } beforeWrites) await beforeWrites(ct);
                ct.ThrowIfCancellationRequested();
                controls.StartWrite();
                EquipmentCommitEvidence expected;
                try
                {
                    expected = await fixture.RegisterFromHttpsAsync(new(terminalId, locationId, actor, metadata.Key, input), controls, ct);
                }
                catch (EquipmentRegistrationDeniedException denied) { return Denial(denied.Decision); }
                catch (ArgumentException) { return Results.BadRequest(); }
                catch (PostgresException error) { return WriteFailure(error, controls); }
                catch (DbUpdateException error) when (error.InnerException is PostgresException pg) { return WriteFailure(pg, controls); }
                catch (DbUpdateException error) when (error.InnerException is NpgsqlException) { return Unconfirmed(); }

                // Only a normally returned commit can enter this section.
                controls.CommitReturned = true;
                if (controls.BeforeObserve is { } beforeObserve) await beforeObserve(expected, ct);
                ct.ThrowIfCancellationRequested();
                controls.ObserverAttempted = true;
                if (controls.FailObserver) return Unconfirmed();
                var confirmation = await CreateAndInstallPhysicalAssetHttpsObserver.ConfirmAsync(
                    fixture, controls.TransformEvidence?.Invoke(expected) ?? expected, ct);
                if (confirmation is null || confirmation.AssetId != expected.Registration.AssetId
                    || confirmation.InstallationId != expected.Registration.InstallationId
                    || confirmation.TerminalId != expected.TerminalId || confirmation.LocationId != expected.LocationId
                    || confirmation.OpenedRecordedAtUtc != expected.OpenedRecordedAtUtc)
                    return Unconfirmed();
                controls.ObserverConfirmed = true;
                if (controls.BeforePublish is { } beforePublish) await beforePublish(expected, ct);
                ct.ThrowIfCancellationRequested();
                return Results.Text(JsonSerializer.Serialize(confirmation, ResponseJson), "application/json", Encoding.UTF8,
                    StatusCodes.Status201Created);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return Results.Empty; }
            catch (NpgsqlException) { return Unconfirmed(); }
            catch (EquipmentCommitAcknowledgementSimulationException) { return Unconfirmed(); }
            finally
            {
                controls.ClientAborted = ct.IsCancellationRequested;
                controls.Finished.TrySetResult();
            }
        }
    }

    private static async Task<EquipmentRegistrationRequest?> ReadInputAsync(HttpContext http)
    {
        if (!http.Request.HasJsonContentType() || http.Request.ContentLength > 4096) return null;
        var buffer = new byte[4097];
        var length = await http.Request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, http.RequestAborted);
        if (length > 4096) return null;
        try
        {
            var input = DeserializeRequest(buffer.AsSpan(0, length));
            return input is { DisplayName: not null, SerialNumberPresence: not null } ? input : null;
        }
        catch (JsonException) { return null; }
    }

    internal static EquipmentRegistrationRequest? DeserializeRequest(ReadOnlySpan<byte> body) =>
        JsonSerializer.Deserialize<EquipmentRegistrationRequest>(body, RequestJson);

    private static IResult Denial(AuthorizationDecision decision) => decision.Reason switch
    {
        AuthorizationReason.InvalidAccount => Results.Unauthorized(),
        AuthorizationReason.InvalidResource or AuthorizationReason.NoMatchingGrant or AuthorizationReason.VisibilityDenied => Results.NotFound(),
        AuthorizationReason.SecurityDataUnavailable => Unconfirmed(),
        _ => Results.StatusCode(StatusCodes.Status403Forbidden)
    };

    private static IResult WriteFailure(PostgresException error, EquipmentHttpsControls controls)
    {
        controls.WriteError = error;
        return error.SqlState switch
        {
            PostgresErrorCodes.InvalidAuthorizationSpecification => Results.Unauthorized(),
            PostgresErrorCodes.CheckViolation when error.MessageText == "Stale location tree precondition." => Results.Conflict(),
            PostgresErrorCodes.UniqueViolation => Results.Conflict(),
            PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.LockNotAvailable => Unconfirmed(),
            PostgresErrorCodes.AdminShutdown or PostgresErrorCodes.CrashShutdown => Unconfirmed(),
            _ when error.SqlState.StartsWith("08", StringComparison.Ordinal) => Unconfirmed(),
            _ => Results.StatusCode(StatusCodes.Status500InternalServerError)
        };
    }

    private static IResult Unconfirmed() => Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
}

internal sealed record EquipmentRegistrationRequest(string? DisplayName, string? Manufacturer, string? Model,
    SerialNumberPresence? SerialNumberPresence, string? SerialNumber);

internal sealed record ScopedEquipmentCommand(Guid TerminalId, Guid LocationId, RecordActorSession Actor, OperationKey Operation,
    EquipmentRegistrationRequest Request);

internal sealed record EquipmentHttpsOperation(OperationKey Key);

internal sealed record EquipmentCommitEvidence(EquipmentRegistration Registration, RecordActorSession Actor, OperationKey Operation, int WriterPid,
    Guid TerminalId, Guid LocationId, long OpenedTreeVersion, DateTime OpenedRecordedAtUtc, DateTime ActorValidUntilUtc);

internal sealed record EquipmentRegistrationResponse(Guid AssetId, Guid InstallationId, Guid TerminalId, Guid LocationId,
    DateTime OpenedRecordedAtUtc);

internal sealed class EquipmentHttpsControls
{
    internal const string WriteApplicationName = "step5c-equipment-write";
    private int attempts;
    internal int Attempts => Volatile.Read(ref attempts);
    internal TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal EquipmentCommitEvidence? Evidence { get; private set; }
    internal PostgresException? WriteError { get; set; }
    internal bool CommitReturned { get; set; }
    internal bool ObserverAttempted { get; set; }
    internal bool ObserverConfirmed { get; set; }
    internal bool ClientAborted { get; set; }
    internal volatile bool SuccessStarted;
    internal volatile bool PrematureSuccessStarted;
    internal bool StaleOpeningTree { get; init; }
    internal bool FailObserver { get; init; }
    internal bool SimulateLostAcknowledgement { get; init; }
    internal bool OmitSessionReceipt { get; init; }
    internal Func<CancellationToken, Task>? BeforeWrites { get; init; }
    internal Func<EquipmentCommitEvidence, CancellationToken, Task>? BeforeCommit { get; init; }
    internal Func<EquipmentCommitEvidence, CancellationToken, Task>? BeforeObserve { get; init; }
    internal Func<EquipmentCommitEvidence, CancellationToken, Task>? BeforePublish { get; init; }
    internal Func<EquipmentCommitEvidence, EquipmentCommitEvidence>? TransformEvidence { get; init; }
    internal IInterceptor? CommitInterceptor => SimulateLostAcknowledgement ? new LostAcknowledgement() : null;

    internal void StartWrite() => Interlocked.Increment(ref attempts);

    internal void MarkSuccessStarting()
    {
        if (!CommitReturned || !ObserverConfirmed) PrematureSuccessStarted = true;
        SuccessStarted = true;
    }

    internal async Task StageAsync(EquipmentCommitEvidence evidence, CancellationToken ct)
    {
        Evidence = evidence;
        if (BeforeCommit is { } beforeCommit) await beforeCommit(evidence, ct);
    }

    private sealed class LostAcknowledgement : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) =>
            throw new EquipmentCommitAcknowledgementSimulationException();
    }
}

// The provider has committed successfully. This simulates its result being unavailable to the caller of the transaction wrapper.
internal sealed class EquipmentCommitAcknowledgementSimulationException : InvalidOperationException;
