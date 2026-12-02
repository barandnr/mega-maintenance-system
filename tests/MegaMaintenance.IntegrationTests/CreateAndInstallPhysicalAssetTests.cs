using System.Net;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Assets;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Domain.Records;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class CreateAndInstallPhysicalAssetTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task ExactLocationGrantCommitsOneDeviceAndItsFirstInstallationWithAudit()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        var result = await pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId);
        await AssertCommittedEquipmentAsync(pilot, result);
    }

    internal static async Task AssertCommittedEquipmentAsync(CreateAndInstallPhysicalAssetTestSupport pilot,
        EquipmentRegistration result, string locationName = "Synthetic initial location")
    {
        await using var observer = pilot.CreateContext();
        var asset = Assert.Single(await observer.PhysicalAssets.AsNoTracking().ToArrayAsync());
        var installation = Assert.Single(await observer.AssetInstallations.AsNoTracking().ToArrayAsync());
        Assert.Equal(result.AssetId, asset.Id);
        Assert.NotEqual(Guid.Empty, asset.Id);
        Assert.Equal(result.InstallationId, installation.Id);
        Assert.Equal(asset.Id, installation.AssetId);
        Assert.Equal(pilot.TerminalId, installation.TerminalId);
        Assert.Equal(pilot.LocationId, installation.LocationId);
        Assert.Equal(1, installation.InstallationNumber);
        Assert.Null(installation.ClosedRecordedAtUtc);
        Assert.Null(installation.FunctionalPositionId);
        Assert.Null(installation.InstalledEffectiveAtUtc);
        Assert.Equal("Synthetic registered equipment", asset.DisplayName);
        Assert.Equal(SerialNumberPresence.Unknown, asset.SerialNumberPresence);
        Assert.Null(asset.SerialNumber);
        Assert.Null(asset.Manufacturer);
        Assert.Null(asset.Model);
        var revision = await observer.LocationRevisions.AsNoTracking()
            .Where(row => row.TerminalId == installation.TerminalId && row.LocationId == installation.LocationId
                && row.TreeVersion <= installation.OpenedTreeVersion)
            .OrderByDescending(row => row.TreeVersion).FirstAsync();
        Assert.Equal(locationName, revision.DisplayName);
        Assert.True(await observer.LocationChangeSets.AnyAsync(row =>
            row.TerminalId == installation.TerminalId && row.TreeVersion == installation.OpenedTreeVersion));

        var responsibilities = await observer.RecordResponsibilities.AsNoTracking()
            .Where(row => row.TargetKind == RecordTargetKind.PhysicalAsset || row.TargetKind == RecordTargetKind.AssetInstallation)
            .ToArrayAsync();
        Assert.Equal(2, responsibilities.Length);
        var assetResponsibility = Assert.Single(responsibilities, row => row.TargetAssetId == asset.Id);
        var installationResponsibility = Assert.Single(responsibilities, row => row.TargetInstallationId == installation.Id);
        Assert.Null(assetResponsibility.WorkTerminalId);
        Assert.Equal(installation.TerminalId, installationResponsibility.WorkTerminalId);

        var events = await observer.AuditEvents.AsNoTracking().Where(row => row.CorrelationId == result.CorrelationId).ToArrayAsync();
        Assert.Equal(5, events.Length);
        var proof = Assert.Single(events, row => row.EventKind == AuditEventKind.ActorValidated);
        var sessionDeadline = await observer.Database.SqlQuery<DateTime>($"""
            SELECT least("IdleExpiresAtUtc","AbsoluteExpiresAtUtc") AS "Value" FROM public."UserSessions"
            WHERE "Id"={pilot.TargetActor.SessionId} AND "UserId"={pilot.TargetActor.AccountId}
            """).SingleAsync();
        Assert.Equal(sessionDeadline, proof.ActorValidUntilUtc);
        Assert.All(events, row =>
        {
            Assert.Equal(pilot.TargetActor.AccountId, row.ActorAccountId);
            Assert.Equal(AuditActorKind.Account, row.ActorKind);
            Assert.Equal(result.TransactionId, row.DatabaseTransactionId);
        });
        Assert.All(responsibilities, responsibility => AssertResponsibility(pilot.TargetActor.AccountId, responsibility, events));
    }

    [Fact]
    public async Task ExactLocationGrantDeniesASecondLocationInTheSameTerminal()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        var secondLocation = await pilot.AddSameTerminalLocationAsync();
        await AssertDeniedAsync(pilot, pilot.TerminalId, secondLocation);
    }

    [Fact]
    public async Task ExactLocationGrantDeniesAnotherTerminal()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        await AssertDeniedAsync(pilot, pilot.OtherTerminalId, pilot.OtherLocationId);
    }

    [Fact]
    public async Task ValidA2SessionWithoutAGrantCannotRegister()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database, issueGrant: false);
        await AssertDeniedAsync(pilot, pilot.TerminalId, pilot.LocationId);
    }

    [Fact]
    public async Task RevokedGrantCannotRegister()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        await pilot.RevokeGrantAsync();
        await AssertDeniedAsync(pilot, pilot.TerminalId, pilot.LocationId);
    }

    [Fact]
    public async Task ExpiredGrantCannotRegister()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database,
            validity: TimeSpan.FromSeconds(30));
        await pilot.WaitForGrantExpirationAsync();
        await AssertDeniedAsync(pilot, pilot.TerminalId, pilot.LocationId);
    }

    [Fact]
    public async Task PreviouslyValidatedActorCannotRegisterAfterSessionRevocation()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        await pilot.RevokeTargetSessionAsync();
        var failure = await Assert.ThrowsAsync<PostgresException>(() => pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId));
        Assert.Equal("28000", failure.SqlState);
        await AssertNoEquipmentAsync(pilot);
    }

    [Fact]
    public async Task StaleInstallationCutRollsBackTheAlreadyInsertedAsset()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        var failure = await Assert.ThrowsAsync<PostgresException>(() =>
            pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId, staleOpeningTree: true));
        Assert.Equal("23514", failure.SqlState);
        Assert.Equal("Stale location tree precondition.", failure.MessageText);
        await AssertNoEquipmentAsync(pilot);
    }

    [Fact]
    public async Task MissingRequiredInstallationAuditRollsBackBothRecordsAndAllTheirEvidence()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        await pilot.SuppressRequiredInstallationMutationAuditAsync();
        var failure = await Assert.ThrowsAsync<PostgresException>(() => pilot.RegisterAsync(pilot.TerminalId, pilot.LocationId));
        Assert.Equal("23514", failure.SqlState);
        Assert.Equal("Record responsibility and audit must commit atomically.", failure.MessageText);
        await AssertNoEquipmentAsync(pilot);
    }

    [Fact]
    public async Task ProductionHostHasNoPilotRoutesOrParentCreateAuthorization()
    {
        await using var pilot = await CreateAndInstallPhysicalAssetTestSupport.CreateAsync(database);
        var keys = DataProtectionTests.CreateKeyConfiguration("valid");
        await using var production = new AuthApiFactory(pilot.ConnectionString, environment: "Production")
            .WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, settings) => settings.AddInMemoryCollection(keys)));
        using var browser = PilotAuthorityBootstrapTests.Browser(PilotAuthorityBootstrapTests.Start(production));
        await using var scope = production.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var operation = CreateAndInstallPhysicalAssetTestSupport.Operation;
        Assert.Null(await services.GetRequiredService<IOperationCatalog>().FindAsync(operation));
        Assert.DoesNotContain(services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText?.StartsWith("/synthetic-step5", StringComparison.Ordinal) == true);
        var decision = await services.GetRequiredService<IOperationAuthorizer>().AuthorizeTypedAsync(new(
            new(pilot.TargetActor.AccountId, AccountKind.MegaPersonnel, true, true), pilot.TargetActor.SessionId, operation,
            new AuthorizationTarget.ParentCreate(new ResourceReference.Location(pilot.LocationId))));
        Assert.Equal(AuthorizationReason.UnknownOperation, decision.Reason);
        Assert.DoesNotContain(typeof(global::Program).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name == typeof(CreateAndInstallPhysicalAssetTests).Assembly.GetName().Name);
        using var response = await browser.GetAsync(CreateAndInstallPhysicalAssetTestSupport.ActorProbeRoute);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await AssertNoEquipmentAsync(pilot);
    }

    private static async Task AssertDeniedAsync(CreateAndInstallPhysicalAssetTestSupport pilot, Guid terminalId, Guid locationId)
    {
        var failure = await Assert.ThrowsAsync<EquipmentRegistrationDeniedException>(() => pilot.RegisterAsync(terminalId, locationId));
        Assert.Equal(AuthorizationReason.NoMatchingGrant, failure.Decision.Reason);
        await AssertNoEquipmentAsync(pilot);
    }

    internal static async Task AssertNoEquipmentAsync(CreateAndInstallPhysicalAssetTestSupport pilot)
    {
        // Pooling is disabled, and the attempted writer transaction has already been disposed.
        await using var observer = pilot.CreateContext();
        Assert.False(await observer.PhysicalAssets.AnyAsync());
        Assert.False(await observer.AssetInstallations.AnyAsync());
        Assert.False(await observer.RecordResponsibilities.AnyAsync(row =>
            row.TargetKind == RecordTargetKind.PhysicalAsset || row.TargetKind == RecordTargetKind.AssetInstallation));
        Assert.False(await observer.AuditEvents.AnyAsync(row => row.ActorAccountId == pilot.TargetActor.AccountId
            || row.TargetKind == RecordTargetKind.PhysicalAsset || row.TargetKind == RecordTargetKind.AssetInstallation));
    }

    private static void AssertResponsibility(Guid actor, RecordResponsibility responsibility, AuditEvent[] events)
    {
        Assert.Equal(actor, responsibility.CreatedByAccountId);
        var ownEvents = events.Where(row => row.RelatedResponsibilityId == responsibility.Id).ToArray();
        Assert.Equal(2, ownEvents.Length);
        Assert.Single(ownEvents, row => row.EventKind == AuditEventKind.RecordMutation);
        var creation = Assert.Single(ownEvents, row => row.EventKind == AuditEventKind.ResponsibilityCreation);
        Assert.Equal(responsibility.CreationAuditEventId, creation.Id);
        Assert.All(ownEvents, row =>
        {
            Assert.Equal(responsibility.TargetKind, row.TargetKind);
            Assert.Equal(responsibility.TargetAssetId, row.TargetAssetId);
            Assert.Equal(responsibility.TargetInstallationId, row.TargetInstallationId);
            Assert.Equal(responsibility.WorkTerminalId, row.ScopeTerminalId);
        });
    }
}
