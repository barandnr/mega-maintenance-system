using System.Data;
using System.Globalization;
using System.Net;
using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Locations;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

internal sealed class CreateAndInstallPhysicalAssetTestSupport(
    PilotAuthorityBootstrapSql pilot, WebApplicationFactory<global::Program> host,
    HttpClient pilotOperator, RecordActorSession operatorActor, RecordActorSession targetActor, Uri address,
    Func<HttpClient, Task<RecordActorSession>> observeActor) : IAsyncDisposable
{
    internal const string ActorProbeRoute = "/synthetic-step5b/actor";
    internal static readonly OperationKey Operation = new("personnel.asset.create-and-install");
    internal static readonly EquipmentRegistrationRequest DirectRegistration =
        new("Synthetic registered equipment", null, null, SerialNumberPresence.Unknown, null);
    internal Guid TerminalId => pilot.TerminalId;
    internal Guid LocationId => pilot.LocationId;
    internal Guid OtherTerminalId => pilot.OtherTerminalId;
    internal Guid OtherLocationId => pilot.OtherLocationId;
    internal string ConnectionString => pilot.ConnectionString;
    internal string ExecutorConnection => pilot.ExecutorConnection;
    internal Guid TerminalGrantId => pilot.TerminalGrantId;
    internal Guid PermissionId => pilot.PermissionId;
    internal RecordActorSession OperatorActor { get; } = operatorActor;
    internal RecordActorSession TargetActor { get; } = targetActor;
    internal Uri Address { get; } = address;
    internal IServiceProvider Services => host.Services;

    internal static async Task<CreateAndInstallPhysicalAssetTestSupport> CreateAsync(IdentityDatabaseFixture database,
        bool issueGrant = true, TimeSpan? validity = null, PilotSetupFault? setupFault = null,
        IStartupFilter? additionalFilter = null, CookieContainer? targetCookies = null, PilotRevocationHooks? revocation = null)
    {
        var pilot = await PilotAuthorityBootstrapSql.CreateAsync(database, validity);
        WebApplicationFactory<global::Program>? host = null;
        HttpClient? pilotOperator = null;
        try
        {
            var probe = new ActorProbe();
            host = PilotAuthorityBootstrapTests.CreateHost(pilot, revocation).WithWebHostBuilder(builder =>
                builder.ConfigureServices(services =>
                {
                    services.AddSingleton<IStartupFilter>(probe);
                    if (additionalFilter is not null) services.AddSingleton(additionalFilter);
                }));
            var address = PilotAuthorityBootstrapTests.Start(host);
            pilotOperator = PilotAuthorityBootstrapTests.Browser(address);
            using var target = PilotAuthorityBootstrapTests.Browser(address, targetCookies);
            await PilotAuthorityBootstrapTests.LoginAsync(pilotOperator, pilot.Operator);
            await PilotAuthorityBootstrapTests.LoginAsync(target, pilot.Target);
            var operatorActor = await probe.ObserveAsync(pilotOperator);
            var targetActor = await probe.ObserveAsync(target);
            Assert.Equal(pilot.Operator.Id, operatorActor.AccountId);
            Assert.Equal(pilot.Target.Id, targetActor.AccountId);
            if (issueGrant)
                await PilotAuthorityBootstrapTests.GrantAsync(pilotOperator, pilot);
            var ready = new CreateAndInstallPhysicalAssetTestSupport(pilot, host, pilotOperator, operatorActor, targetActor, address, probe.ObserveAsync);
            if (setupFault is not null) await setupFault.BeforeReturn(ready);
            return ready;
        }
        catch (Exception failure)
        {
            pilotOperator?.Dispose();
            ValueTask ShutdownHost() => host?.DisposeAsync() ?? ValueTask.CompletedTask;
            await CleanupFailedSetupAsync(failure,
                setupFault is null ? ShutdownHost : () => setupFault.ShutdownHost(ShutdownHost), pilot.DisposeAsync);
            throw;
        }
    }

    private static async Task CleanupFailedSetupAsync(Exception failure, Func<ValueTask> shutdownHost, Func<ValueTask> disposeFixture)
    {
        var failures = new List<Exception> { failure };
        try { await shutdownHost(); }
        catch (Exception shutdownFailure) { failures.Add(shutdownFailure); }
        try { await disposeFixture(); }
        catch (Exception disposalFailure) { failures.Add(disposalFailure); }
        if (failures.Count > 1)
            throw new AggregateException("Pilot setup and cleanup failed.", failures);
    }

    internal Task<NpgsqlConnection> OpenObserverAsync() => pilot.OpenAdminAsync();

    internal Task IssueGrantAsync() => PilotAuthorityBootstrapTests.GrantAsync(pilotOperator, pilot);

    internal Task RevokeGrantAsync(CancellationToken ct = default) => PilotAuthorityBootstrapTests.RevokeAsync(pilotOperator, ct);

    internal Task WaitForGrantExpirationAsync() => pilot.WaitForExpirationAsync();

    internal Task RevokeTargetSessionAsync() => pilot.RevokeSessionsAsync(pilot.Target);

    internal async Task<RecordActorSession> OpenSecondTargetSessionAsync()
    {
        using var browser = PilotAuthorityBootstrapTests.Browser(Address);
        await PilotAuthorityBootstrapTests.LoginAsync(browser, pilot.Target);
        return await observeActor(browser);
    }

    internal async Task<RecordActorSession> OpenIndependentTargetSessionAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var target = await SessionTestAccounts.CreateAsync(Services, kind: AccountKind.MegaPersonnel);
        using var browser = PilotAuthorityBootstrapTests.Browser(Address);
        await PilotAuthorityBootstrapTests.LoginAsync(browser, target);
        var actor = await observeActor(browser);
        ct.ThrowIfCancellationRequested();
        Assert.Equal(target.Id, actor.AccountId);
        Assert.NotEqual(TargetActor.AccountId, actor.AccountId);
        Assert.NotEqual(TargetActor.SessionId, actor.SessionId);
        return actor;
    }

    internal async Task<HttpClient> CreateOperatorBrowserAsync()
    {
        var browser = PilotAuthorityBootstrapTests.Browser(Address);
        try
        {
            await PilotAuthorityBootstrapTests.LoginAsync(browser, pilot.Operator);
            return browser;
        }
        catch
        {
            browser.Dispose();
            throw;
        }
    }

    internal async Task<Guid> AddSameTerminalLocationAsync()
    {
        await using var db = CreateContext();
        var location = Location.Create(Guid.NewGuid(), TerminalId, null, "Synthetic unauthorized location", TimeProvider.System);
        await new RecordAuditTransaction(db, new CapturedActor(OperatorActor)).ExecuteAsync(_ =>
        {
            db.Locations.Add(location);
            return Task.CompletedTask;
        }, IsolationLevel.Serializable);
        return location.Id;
    }

    internal async Task SuppressRequiredInstallationMutationAuditAsync()
    {
        // This fault leaves the production capture and deferred completeness triggers installed.
        await using var db = await pilot.OpenAdminAsync();
        await HistoryTestSupport.ExecuteAsync(db, """
            CREATE FUNCTION step5a_pilot.omit_equipment_mutation_audit() RETURNS trigger
            LANGUAGE plpgsql SET search_path=pg_catalog,pg_temp AS $fault$ BEGIN RETURN NULL; END $fault$;
            CREATE TRIGGER zz_step5b_missing_equipment_audit BEFORE INSERT ON maintenance."AuditEvents"
                FOR EACH ROW WHEN (NEW."EventKind"=2 AND NEW."TargetKind"=8)
                EXECUTE FUNCTION step5a_pilot.omit_equipment_mutation_audit();
            """);
    }

    internal async Task<EquipmentRegistration> RegisterAsync(Guid terminalId, Guid locationId, bool staleOpeningTree = false,
        RegistrationRaceHooks? race = null, CancellationToken cancellationToken = default) =>
        Assert.IsType<EquipmentRegistration>((await RegisterCoreAsync(new(terminalId, locationId, TargetActor, Operation, DirectRegistration),
            staleOpeningTree, race, null, cancellationToken)).Registration);

    internal async Task<EquipmentCommitEvidence> RegisterFromHttpsAsync(ScopedEquipmentCommand command, EquipmentHttpsControls controls,
        CancellationToken cancellationToken) =>
        Assert.IsType<EquipmentCommitEvidence>((await RegisterCoreAsync(command, controls.StaleOpeningTree,
            new(EquipmentHttpsControls.WriteApplicationName), controls, cancellationToken)).Evidence);

    internal Task RegisterCommandAsync(ScopedEquipmentCommand command, string applicationName, EquipmentCommandHooks hooks,
        CancellationToken ct, AuthorityGrantPair? authorityGrantPair = null) =>
        RegisterCoreAsync(command, false, new(applicationName), null, ct, hooks, authorityGrantPair);

    private async Task<(EquipmentRegistration? Registration, EquipmentCommitEvidence? Evidence)> RegisterCoreAsync(
        ScopedEquipmentCommand command, bool staleOpeningTree,
        RegistrationRaceHooks? race, EquipmentHttpsControls? https, CancellationToken cancellationToken, EquipmentCommandHooks? hooks = null,
        AuthorityGrantPair? authorityGrantPair = null)
    {
        // The migration login is confined to this test fixture. The host's normal DI and A2 connections use the runtime login.
        await using var db = CreateContext(race?.ApplicationName, race?.IncludeErrorDetail == true, race?.CommandTimeout, https?.CommitInterceptor);
        var actor = new CapturedActor(command.Actor);
        EquipmentRegistration? result = null;
        EquipmentCommitEvidence? evidence = null;
        var authority = authorityGrantPair ?? new(pilot.TerminalGrantId, pilot.PermissionId);
        await new RecordAuditTransaction(db, actor).ExecuteAsync(async ct =>
        {
            var ownsCommand = hooks is null || await hooks.TryReserve(db, ct);
            var target = new AuthorizationTarget.ParentCreate(new ResourceReference.Location(command.LocationId));
            var authorization = await RequireAuthorizationAsync(db, target, command, authority, ct);
            if (!ownsCommand)
            {
                // A conflict can wait for the original transaction. Read only after fresh authorization.
                await hooks!.ReadExisting(db, ct);
                return;
            }
            var resolved = Assert.IsType<ResourceResolution.Found>(authorization.Evidence.Resolution).Resource;
            var tree = await db.TerminalLocationHistoryHeads.Where(row => row.TerminalId == resolved.TerminalId)
                .Select(row => row.LastTreeVersion).SingleAsync(ct);
            var input = command.Request;
            var asset = PhysicalAsset.Create(Guid.NewGuid(), input.DisplayName!, input.Manufacturer, input.Model,
                input.SerialNumber, input.SerialNumberPresence!.Value, authorization);
            db.PhysicalAssets.Add(asset);
            await db.SaveChangesAsync(ct);

            // Send the opening command on the same lease after the asset INSERT becomes visible to PostgreSQL.
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
            if (race?.Pause is { } beforeInstallation)
                await beforeInstallation(RegistrationPhase.BeforeInstallation, connection, ct);
            await using var open = new NpgsqlCommand("""
                SELECT "Id" FROM maintenance.asset_installation_open($1,$2,$3,p_expected_tree => $4)
                """, connection, transaction);
            open.Parameters.AddWithValue(asset.Id);
            open.Parameters.AddWithValue(resolved.TerminalId);
            open.Parameters.AddWithValue(command.LocationId);
            open.Parameters.AddWithValue(staleOpeningTree ? tree + 1 : tree);
            var installationId = Assert.IsType<Guid>(await open.ExecuteScalarAsync(ct));

            var correlation = await db.Database.SqlQueryRaw<Guid>(
                """SELECT (maintenance.record_audit_assert_actor())."CorrelationId" AS "Value" """).SingleAsync(ct);
            var xid = await db.Database.SqlQueryRaw<string>(
                """SELECT pg_current_xact_id()::text AS "Value" """).SingleAsync(ct);
            if (race?.Pause is { } beforeFinalCheck)
                await beforeFinalCheck(RegistrationPhase.BeforeFinalCheck, connection, ct);
            result = new(asset.Id, installationId, correlation, ulong.Parse(xid, CultureInfo.InvariantCulture));
            if (https is not null || hooks is not null)
            {
                var opening = await db.AssetInstallations.AsNoTracking().Where(row => row.Id == installationId)
                    .Select(row => new { row.OpenedTreeVersion, row.OpenedRecordedAtUtc }).SingleAsync(ct);
                var validUntil = await db.Database.SqlQueryRaw<DateTime>(
                    """SELECT (maintenance.record_audit_assert_actor())."ActorValidUntilUtc" AS "Value" """).SingleAsync(ct);
                if (https?.OmitSessionReceipt != true)
                    await EquipmentSessionReceipt.AppendAsync(db, actor.Current, command.Operation, asset.Id, installationId, ct);
                evidence = new(result, actor.Current, command.Operation, connection.ProcessID, resolved.TerminalId, command.LocationId,
                    opening.OpenedTreeVersion, opening.OpenedRecordedAtUtc, validUntil);
                if (https is not null) await https.StageAsync(evidence, ct);
                if (hooks is not null) await hooks.Complete(db, evidence, ct);
            }
            await RequireAuthorizationAsync(db, target, command, authority, ct);
        }, cancellationToken: cancellationToken);
        return (result, evidence);
    }

    private static async Task<PilotAuthorization> RequireAuthorizationAsync(MaintenanceContext db,
        AuthorizationTarget.ParentCreate target, ScopedEquipmentCommand command, AuthorityGrantPair authority, CancellationToken ct)
    {
        var authorization = await ReadAuthorizationAsync(db, target, command, authority, ct);
        var decision = await new OperationAuthorizer(authorization, authorization, authorization)
            .AuthorizeTypedAsync(authorization.Evidence.Request, ct);
        if (!decision.IsAllowed)
            throw new EquipmentRegistrationDeniedException(decision);
        return authorization;
    }

    private static async Task<PilotAuthorization> ReadAuthorizationAsync(MaintenanceContext db,
        AuthorizationTarget.ParentCreate target, ScopedEquipmentCommand command, AuthorityGrantPair authority, CancellationToken ct)
    {
        var actor = command.Actor;
        // RecordAuditTransaction has already taken the account and session locks with this exact A2 pair.
        var accountKind = await db.Database.SqlQuery<int>($"""
            SELECT u."AccountKind"::integer AS "Value"
            FROM public."AspNetUsers" u
            JOIN public."UserSessions" s ON s."UserId"=u."Id"
            WHERE u."Id"={actor.AccountId} AND s."Id"={actor.SessionId}
                AND u."Id"=(maintenance.record_audit_assert_actor())."ActorAccountId"
                AND u."IsActive" AND NOT u."TwoFactorEnabled"
                AND s."SecurityStampAtIssue"=u."SecurityStamp" AND s."RevokedAtUtc" IS NULL
            """).SingleAsync(ct);
        var request = new TypedAuthorizationRequest(new(actor.AccountId, (AccountKind)accountKind, true, true),
            actor.SessionId, command.Operation, target);

        var locationId = Assert.IsType<ResourceReference.Location>(target.Parent).LocationId;
        var location = await db.Locations.AsNoTracking().Where(row => row.Id == locationId)
            .Select(row => new { row.TerminalId }).SingleOrDefaultAsync(ct);
        ResourceResolution resolution = location switch
        {
            null => new ResourceResolution.Missing(),
            _ when location.TerminalId != command.TerminalId => new ResourceResolution.ContextMismatch(),
            _ => new ResourceResolution.Found(new(target, location.TerminalId, ResourceVisibility.SharedPhysical))
        };

        var grant = (await db.AccountTerminalGrants.FromSql($"""
            SELECT * FROM maintenance."AccountTerminalGrants"
            WHERE "Id"={authority.GrantId} AND "AccountId"={actor.AccountId} FOR SHARE
            """).AsNoTracking().ToArrayAsync(ct)).SingleOrDefault();
        var permission = grant is null ? null : (await db.AccountPermissionGrants.FromSql($"""
            SELECT * FROM maintenance."AccountPermissionGrants"
            WHERE "Id"={authority.PermissionId} AND "TerminalGrantId"={grant.Id} FOR SHARE
            """).AsNoTracking().ToArrayAsync(ct)).SingleOrDefault();
        var observedAt = await db.Database.SqlQueryRaw<DateTime>(
            """SELECT clock_timestamp() AS "Value" """).SingleAsync(ct);
        if (grant is null || permission is null || grant.ScopeKind != AuthorityScopeKind.Terminal
            || permission.ResourceSelectorKind != AuthoritySelectorKind.SingleRecord
            || permission.ResourceKind != AuthorityResourceKind.Location || permission.ResourceId is not { } approvedLocation
            || permission.MayDelegate)
            return new(new(request, resolution, []), observedAt);

        // Only the existing fixture writer can read the private source-chain helper. SET LOCAL is transaction-scoped.
        await db.Database.ExecuteSqlRawAsync("SET LOCAL ROLE mega_record_audit_writer", ct);
        var syntheticApproval = await db.Database.SqlQuery<DateTime?>($"""
            SELECT a.ends AS "Value" FROM step5a_pilot.approval a
            WHERE a.target_id={actor.AccountId} AND a.terminal_id={grant.TerminalId}
                AND a.location_id={approvedLocation} AND a.operation={permission.OperationKey}
                AND a.terminal_grant_id={grant.Id} AND a.permission_id={permission.Id}
                AND maintenance.authority_permission_live(a.permission_id)
            """).SingleOrDefaultAsync(ct);
        await db.Database.ExecuteSqlRawAsync("RESET ROLE", ct);

        var scope = new AuthorityScopeReference.Terminal(grant.TerminalId);
        var key = new OperationKey(permission.OperationKey);
        var terminal = new TerminalAuthorityGrant(grant.Id, grant.AccountId, grant.AccountKind, grant.RoleCode, scope,
            (ResourceAccessMode)grant.AccessMode, new(grant.ValidFromUtc, grant.ValidUntilUtc), grant.RevokedAtUtc is not null);
        var permit = new PermissionAuthorityGrant(permission.Id, permission.TerminalGrantId, key,
            new PermissionSelector.SingleRecord(new ResourceReference.Location(approvedLocation)),
            new(permission.GrantedAtUtc, permission.ValidUntilUtc), permission.RevokedAtUtc is not null);
        // The relationship is synthetic. Its exact scope and deadline come from the fixture's committed approval row.
        var period = new AuthorityPeriod(permission.GrantedAtUtc, syntheticApproval);
        var path = new CompleteAuthorityPath(terminal, permit, null, null,
            syntheticApproval.HasValue ? new(scope, period) : null,
            syntheticApproval.HasValue ? new(grant.Id, permission.Id, key, scope, period, AuthoritySourceState.Live) : null);
        return new(new(request, resolution, [path]), observedAt);
    }

    internal MaintenanceContext CreateContext(string? applicationName = null, bool includeErrorDetail = false, int? commandTimeout = null,
        IInterceptor? interceptor = null)
    {
        var connection = new NpgsqlConnectionStringBuilder(pilot.ConnectionString) { Pooling = false, ApplicationName = applicationName };
        if (includeErrorDetail) connection.IncludeErrorDetail = true;
        if (commandTimeout.HasValue) connection.CommandTimeout = commandTimeout.Value;
        var options = new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(connection.ConnectionString);
        if (interceptor is not null) options.AddInterceptors(interceptor);
        return new(options.Options);
    }

    public async ValueTask DisposeAsync()
    {
        pilotOperator.Dispose();
        try
        {
            await host.DisposeAsync();
        }
        finally
        {
            await pilot.DisposeAsync();
        }
    }

    private sealed class ActorProbe : IStartupFilter
    {
        private RecordActorSession? observed;

        internal async Task<RecordActorSession> ObserveAsync(HttpClient browser)
        {
            observed = null;
            using var response = await browser.GetAsync(ActorProbeRoute);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return Assert.IsType<RecordActorSession>(observed);
        }

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapGet(ActorProbeRoute, (HttpContext http, IRecordActorContext context) =>
            {
                if (SessionCookieEvents.GetTrustedActor(http) is not { } trusted || context.Current is not { } actor
                    || actor.AccountId != trusted.AccountId || actor.SessionId != trusted.SessionId)
                    return Results.Unauthorized();
                // The actor never goes into the HTTP response. The write uses this identity and revalidates it in its DB transaction.
                observed = actor;
                return Results.NoContent();
            }).RequireAuthorization("SessionOnly"));
        };
    }

    private sealed record CapturedActor(RecordActorSession Current) : IRecordActorContext;

    private sealed class PilotAuthorization(TypedAuthorizationEvidence evidence, DateTime observedAt)
        : TimeProvider, IAuthorizationEvidenceReader, IOperationCatalog
    {
        internal TypedAuthorizationEvidence Evidence { get; } = evidence;
        public override DateTimeOffset GetUtcNow() => observedAt;

        public Task<OperationDefinition?> FindAsync(OperationKey key, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var policy = key == Operation ? StaticAuthorityPolicy.Find(key.Value) : null;
            return Task.FromResult<OperationDefinition?>(policy is null ? null :
                new(key, policy.AccountKind, (ResourceVisibility)policy.Visibility, (ResourceAccessMode)policy.AccessMode)
                {
                    TypedMetadata = new(policy.ResourceKinds.Single(), AuthorizationTargetKind.ParentCreate, policy.Projection)
                });
        }

        public Task<TypedAuthorizationEvidence?> ReadTypedAsync(TypedAuthorizationRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<TypedAuthorizationEvidence?>(request == Evidence.Request ? Evidence : null);
        }

        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Pilot equipment registration requires typed authorization.");
    }
}

internal sealed record PilotSetupFault(Func<CreateAndInstallPhysicalAssetTestSupport, Task> BeforeReturn,
    Func<Func<ValueTask>, ValueTask> ShutdownHost);

internal sealed record EquipmentRegistration(Guid AssetId, Guid InstallationId, Guid CorrelationId, ulong TransactionId);

internal sealed record EquipmentCommandHooks(Func<MaintenanceContext, CancellationToken, Task<bool>> TryReserve,
    Func<MaintenanceContext, CancellationToken, Task> ReadExisting,
    Func<MaintenanceContext, EquipmentCommitEvidence, CancellationToken, Task> Complete);

internal sealed class EquipmentRegistrationDeniedException(AuthorizationDecision decision)
    : InvalidOperationException("Pilot equipment registration was denied.")
{
    internal AuthorizationDecision Decision { get; } = decision;
}
