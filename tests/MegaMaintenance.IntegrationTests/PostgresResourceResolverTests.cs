using System.Data;
using System.Data.Common;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Domain.Identity;
using MegaMaintenance.Infrastructure.Authorization;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PostgresResourceResolverTests(IdentityDatabaseFixture database)
{
    private static readonly string[] OpeningNames = ["Synthetic old root", "Synthetic installed leaf"];
    [Fact]
    public async Task TerminalLocationAndPositionUseActualRowsAndRejectRouteScopeAssertions()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        ResourceReference[] references = [new ResourceReference.Terminal(data.TerminalId), new ResourceReference.Location(data.LocationId),
            new ResourceReference.FunctionalPosition(store.Records.PositionId)];
        foreach (var reference in references)
        {
            var found = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(reference, data.TerminalId)));
            Assert.Equal(data.TerminalId, found.Resource.TerminalId);
            Assert.Equal(ResourceVisibility.SharedPhysical, found.Resource.Visibility);
            Assert.NotNull(found.Resource.ObservedAtUtc);
            Assert.Null(found.Resource.HistoricalBasis);
            Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(Current(reference, data.OtherTerminalId)));
        }
        ResourceReference[] missing = [new ResourceReference.Terminal(Guid.NewGuid()), new ResourceReference.Location(Guid.NewGuid()),
            new ResourceReference.FunctionalPosition(Guid.NewGuid()), new ResourceReference.PhysicalAsset(Guid.NewGuid()),
            new ResourceReference.AssetInstallation(Guid.NewGuid())];
        foreach (var reference in missing) Assert.IsType<ResourceResolution.Missing>(await resolver.ResolveAsync(Current(reference)));
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task ActualResolvedResourcesWithoutAuthorityPathsNeverProduceAllow()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        await using var context = Context(store.ConnectionString);
        var asset = new ResourceReference.PhysicalAsset(store.Records.Installations.AssetId);
        AuthorizationTarget[] targets = [new AuthorizationTarget.Current(asset),
            new AuthorizationTarget.HistoricalSnapshot(asset, new DateTimeOffset(await DatabaseNowAsync(context)))];
        foreach (var target in targets)
            foreach (var kind in new[] { AccountKind.Customer, AccountKind.MegaPersonnel })
            {
                var resolution = Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(context).ResolveAsync(new(target)));
                Assert.Null(resolution.Resource.HistoricalBasis);
                var prefix = kind == AccountKind.Customer ? "customer" : "personnel";
                var suffix = target is AuthorizationTarget.HistoricalSnapshot ? ".history.read" : ".read";
                var request = new TypedAuthorizationRequest(new(Guid.NewGuid(), kind, true, true), Guid.NewGuid(), new(prefix + ".inventory" + suffix), target);
                var evidence = new ResourceOnlyEvidence(request, resolution);
                var decision = await new OperationAuthorizer(evidence, evidence, TimeProvider.System).AuthorizeTypedAsync(request);
                Assert.Equal(AuthorizationOutcome.Deny, decision.Outcome);
                Assert.Equal(AuthorizationReason.NoMatchingGrant, decision.Reason);
                Assert.False(decision.IsAllowed);
            }
    }

    [Fact]
    public async Task CurrentAssetNeedsOneOpenInstallationAndNeverFallsBackToItsClosedRecord()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        var request = Current(new ResourceReference.PhysicalAsset(data.AssetId));
        var uninstalled = await AddAssetAsync(store);
        Assert.IsType<ResourceResolution.NoOpenInstallation>(await resolver.ResolveAsync(Current(new ResourceReference.PhysicalAsset(uninstalled))));
        var found = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(request));
        Assert.Equal(new CurrentInstallationEvidence(store.Records.InstallationId, data.AssetId, data.TerminalId), found.Resource.CurrentInstallation);
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(request with { ExpectedTerminalId = data.OtherTerminalId }));
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(request with { ExpectedAssetId = Guid.NewGuid() }));
        await CloseAsync(store, data.AssetId, store.Records.InstallationId);
        Assert.IsType<ResourceResolution.NoOpenInstallation>(await resolver.ResolveAsync(request));
        var detached = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(new ResourceReference.AssetInstallation(store.Records.InstallationId), data.TerminalId, data.AssetId)));
        Assert.Null(detached.Resource.CurrentInstallation); // An installation record is not an asset's current scope.
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(Current(new ResourceReference.AssetInstallation(store.Records.InstallationId), asset: Guid.NewGuid())));
    }

    [Fact]
    public async Task HistoricalIntervalsAreHalfOpenAndLaterInstallationCannotReplaceAnEarlierCut()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        await CloseAsync(store, data.AssetId, store.Records.InstallationId);
        var old = await context.AssetInstallations.AsNoTracking().SingleAsync(r => r.Id == store.Records.InstallationId);
        var newLocation = await AddLocationAsync(store, "Synthetic next location");
        var next = await InstallAsync(store, data.AssetId, newLocation, store.Records.PositionId);
        var later = await context.AssetInstallations.AsNoTracking().SingleAsync(r => r.Id == next);
        Assert.True(old.ClosedRecordedAtUtc < later.OpenedRecordedAtUtc);
        var middle = old.OpenedRecordedAtUtc.AddTicks((old.ClosedRecordedAtUtc!.Value.Ticks - old.OpenedRecordedAtUtc.Ticks) / 2);
        var asset = new ResourceReference.PhysicalAsset(data.AssetId);
        foreach (var instant in new[] { old.OpenedRecordedAtUtc, middle })
        {
            var found = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(asset, instant)));
            var details = Assert.IsType<ResolvedRecordContext.InstallationOpening>(found.Resource.RecordContext);
            Assert.Equal(old.Id, details.InstallationId);
            Assert.Equal(old.LocationId, details.LocationId);
            Assert.Null(found.Resource.CurrentInstallation);
            Assert.Null(found.Resource.HistoricalBasis); // No fabricated personnel/customer authority basis.
        }
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(asset, old.OpenedRecordedAtUtc.AddTicks(-10))));
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(asset, old.ClosedRecordedAtUtc.Value)));
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(new ResourceReference.AssetInstallation(old.Id), old.ClosedRecordedAtUtc.Value)));
        var atNext = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(asset, later.OpenedRecordedAtUtc)));
        Assert.Equal(next, Assert.IsType<ResolvedRecordContext.InstallationOpening>(atNext.Resource.RecordContext).InstallationId);
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(asset, later.OpenedRecordedAtUtc) with { ExpectedTerminalId = data.OtherTerminalId }));
        Assert.Equal(next, Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(asset))).Resource.CurrentInstallation!.InstallationId);
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(asset, DateTime.UtcNow.AddYears(1))));
        await CloseAsync(store, data.AssetId, next);
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await store.Records.BeginActorAsync(connection);
        await using var transfer = data.OpenCommand(connection, data.AssetId, data.OtherTerminalId, data.OtherLocationId);
        var refused = await Assert.ThrowsAsync<PostgresException>(() => transfer.ExecuteScalarAsync());
        Assert.Equal("23514", refused.SqlState); // Existing B2.6 transfer boundary is preserved.
        await transaction.RollbackAsync();
        Assert.Equal(old.Id, Assert.IsType<ResolvedRecordContext.InstallationOpening>(
            Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(asset, middle))).Resource.RecordContext).InstallationId);
    }

    [Fact]
    public async Task OpeningTreeAndPositionRevisionRemainFixedAfterRenameReparentAndTagChange()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        var oldRoot = await AddLocationAsync(store, "Synthetic old root");
        var nextRoot = await AddLocationAsync(store, "Synthetic next root");
        var leaf = await AddLocationAsync(store, "Synthetic installed leaf", oldRoot);
        var position = await AddPositionAsync(store, tag: "Synthetic old tag");
        var asset = await AddAssetAsync(store);
        var installation = await InstallAsync(store, asset, leaf, position);
        await MutateAsync(store, IsolationLevel.Serializable, async connection =>
        {
            await ExecuteAsync(connection, "UPDATE maintenance.\"Locations\" SET \"DisplayName\"=@name WHERE \"Id\"=@id", ("name", "Synthetic renamed root"), ("id", oldRoot));
            await ExecuteAsync(connection, "UPDATE maintenance.\"Locations\" SET \"ParentId\"=@parent WHERE \"Id\"=@id", ("parent", nextRoot), ("id", leaf));
        });
        await MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
        {
            await using var revision = data.Positions.Revision(connection, position, 2, 1, "Synthetic new position", "Synthetic new tag");
            await revision.ExecuteNonQueryAsync();
        });
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        var now = await DatabaseNowAsync(context);
        var found = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(new ResourceReference.AssetInstallation(installation), now)));
        var opening = Assert.IsType<ResolvedRecordContext.InstallationOpening>(found.Resource.RecordContext);
        Assert.Equal(new[] { oldRoot, leaf }, opening.LocationPath.Select(n => n.Reference.LocationId));
        Assert.Equal(OpeningNames, opening.LocationPath.Select(n => n.DisplayName));
        Assert.Equal(oldRoot, opening.LocationPath[1].ParentId);
        Assert.Equal(1, opening.Position!.Reference.RevisionNumber);
        Assert.Equal(position, opening.Position.Reference.PositionId);
        Assert.Equal("Synthetic old tag", opening.Position.TagNumber);
        Assert.Equal(nextRoot, (await context.Locations.AsNoTracking().SingleAsync(r => r.Id == leaf)).ParentId);
        Assert.Equal("Synthetic new tag", (await context.FunctionalPositionRevisions.SingleAsync(r => r.PositionId == position && r.RevisionNumber == 2)).TagNumber);
        Assert.Null(found.Resource.HistoricalBasis);
        Assert.True(opening.OpenedTreeVersion < await context.TerminalLocationHistoryHeads.Where(h => h.TerminalId == data.TerminalId).Select(h => h.LastTreeVersion).SingleAsync());
    }

    [Fact]
    public async Task OpeningCutSelectsFinalRevisionWithinOneTreeVersion()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var location = await AddLocationAsync(store, "Synthetic initial name");
        await MutateAsync(store, IsolationLevel.Serializable, async connection =>
        {
            await ExecuteAsync(connection, "UPDATE maintenance.\"Locations\" SET \"DisplayName\"=@name WHERE \"Id\"=@id", ("name", "Synthetic intermediate name"), ("id", location));
            await ExecuteAsync(connection, "UPDATE maintenance.\"Locations\" SET \"DisplayName\"=@name WHERE \"Id\"=@id", ("name", "Synthetic final name"), ("id", location));
        });
        var asset = await AddAssetAsync(store);
        var installation = await InstallAsync(store, asset, location);
        await using var context = Context(store.ConnectionString);
        var revisions = await context.LocationRevisions.Where(r => r.LocationId == location && r.RevisionNumber > 1).ToArrayAsync();
        Assert.Equal(2, revisions.Length);
        Assert.Equal(revisions[0].TreeVersion, revisions[1].TreeVersion);
        var found = Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(context).ResolveAsync(
            History(new ResourceReference.AssetInstallation(installation), await DatabaseNowAsync(context))));
        var node = Assert.Single(Assert.IsType<ResolvedRecordContext.InstallationOpening>(found.Resource.RecordContext).LocationPath);
        Assert.Equal("Synthetic final name", node.DisplayName);
        Assert.Equal(3, node.Reference.RevisionNumber);
    }

    [Fact]
    public async Task MissingOrContradictoryOpeningReferencesNeverFallBackToCurrentRecords()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var root = await AddLocationAsync(store, "Synthetic historical ancestor");
        var leaf = await AddLocationAsync(store, "Synthetic historical leaf", root);
        var asset = await AddAssetAsync(store);
        var installation = await InstallAsync(store, asset, leaf, store.Records.PositionId);
        await using var clock = Context(store.ConnectionString);
        var target = History(new ResourceReference.AssetInstallation(installation), await DatabaseNowAsync(clock));
        foreach (var mode in new[] { "missing-ancestor", "wrong-position-revision", "wrong-position-id", "wrong-position-terminal" })
        {
            var reader = new ControlledReader(mode);
            await using var context = Context(store.ConnectionString, reader);
            var result = await new PostgresResourceResolver(context).ResolveAsync(target);
            Assert.True(reader.Failure is null, reader.Failure?.ToString());
            Assert.True(result is ResourceResolution.BrokenRequiredReference, $"{mode}: expected BrokenRequiredReference, observed {result.GetType().Name}");
        }
        Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(clock).ResolveAsync(target));
    }

    [Theory]
    [InlineData("opening-id")]
    [InlineData("opening-terminal")]
    [InlineData("opening-tree")]
    public async Task OpeningLocationRejectsContradictoryReturnedIdentityAndTree(string mode)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        var laterLocation = await AddLocationAsync(store, "Synthetic later location");
        await using var clock = Context(store.ConnectionString);
        var laterTree = await clock.LocationRevisions.Where(r => r.LocationId == laterLocation).Select(r => r.TreeVersion).SingleAsync();
        var replacement = mode == "opening-terminal"
            ? new ResourceReference.LocationRevision(data.OtherTerminalId, data.OtherLocationId, 1)
            : new ResourceReference.LocationRevision(data.TerminalId, laterLocation, 1);
        var reader = new ControlledReader(mode, replacement, replacementTreeVersion: laterTree);
        await using var context = Context(store.ConnectionString, reader);
        var result = await new PostgresResourceResolver(context).ResolveAsync(
            History(new ResourceReference.AssetInstallation(store.Records.InstallationId), await DatabaseNowAsync(clock)));
        Assert.True(reader.Failure is null, reader.Failure?.ToString());
        Assert.IsType<ResourceResolution.BrokenRequiredReference>(result);
    }

    [Theory]
    [InlineData("location", "id")]
    [InlineData("location", "terminal")]
    [InlineData("location", "revision")]
    [InlineData("position", "id")]
    [InlineData("position", "terminal")]
    [InlineData("position", "revision")]
    public async Task ExactHistoricalRevisionRejectsContradictoryReturnedCompositeKey(string kind, string component)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        var otherPosition = await AddPositionAsync(store, terminal: data.OtherTerminalId);
        var otherLocation = await AddLocationAsync(store, "Synthetic alternative revision");
        ResourceReference requested = kind == "location"
            ? new ResourceReference.LocationRevision(data.TerminalId, data.LocationId, 1)
            : new ResourceReference.PositionRevision(data.TerminalId, store.Records.PositionId, 1);
        var locationReplacement = component == "terminal"
            ? new ResourceReference.LocationRevision(data.OtherTerminalId, data.OtherLocationId, 1)
            : new ResourceReference.LocationRevision(data.TerminalId, otherLocation, 1);
        var positionReplacement = new ResourceReference.PositionRevision(data.OtherTerminalId, otherPosition, 1);
        var reader = new ControlledReader("direct-" + kind + "-" + component, locationReplacement, positionReplacement);
        await using var clock = Context(store.ConnectionString);
        await using var context = Context(store.ConnectionString, reader);
        var result = await new PostgresResourceResolver(context).ResolveAsync(History(requested, await DatabaseNowAsync(clock)));
        Assert.True(reader.Failure is null, reader.Failure?.ToString());
        Assert.IsType<ResourceResolution.BrokenRequiredReference>(result);
    }

    [Fact]
    public async Task HistoricalOpeningDoesNotReadTodaysReparentedBranch()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        var newParent = await AddLocationAsync(store, "Synthetic current parent");
        await MutateAsync(store, IsolationLevel.Serializable, connection => ExecuteAsync(connection,
            "UPDATE maintenance.\"Locations\" SET \"ParentId\"=@parent WHERE \"Id\"=@id", ("parent", newParent), ("id", data.LocationId)));
        await using var clock = Context(store.ConnectionString);
        await using var context = Context(store.ConnectionString, new ControlledReader("current-tree-unavailable"));
        var found = Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(context).ResolveAsync(
            History(new ResourceReference.AssetInstallation(store.Records.InstallationId), await DatabaseNowAsync(clock))));
        var node = Assert.Single(Assert.IsType<ResolvedRecordContext.InstallationOpening>(found.Resource.RecordContext).LocationPath);
        Assert.Equal(data.LocationId, node.Reference.LocationId);
        Assert.Null(node.ParentId);
    }

    [Theory]
    [InlineData("clock")]
    [InlineData("mismatch")]
    [InlineData("commit")]
    public async Task CallerCancellationAfterSuccessfulDependencyCompletionAlwaysPropagates(string boundary)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        using var cancellation = new CancellationTokenSource();
        var reader = new CancelAfterRead(boundary, cancellation);
        var commit = new CancelAfterCommit(cancellation);
        await using var context = Context(store.ConnectionString, boundary == "commit" ? commit : reader);
        var request = boundary == "clock"
            ? History(new ResourceReference.Terminal(data.TerminalId), DateTime.UtcNow.AddDays(1))
            : Current(new ResourceReference.Terminal(data.TerminalId), boundary == "mismatch" ? data.OtherTerminalId : null);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgresResourceResolver(context).ResolveAsync(request, cancellation.Token));
        Assert.True(cancellation.IsCancellationRequested);
        Assert.Null(context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task CompositeRevisionsRequireExactTerminalIdRevisionAndRecordedAvailability()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        var now = await DatabaseNowAsync(context);
        var location = new ResourceReference.LocationRevision(data.TerminalId, data.LocationId, 1);
        var position = new ResourceReference.PositionRevision(data.TerminalId, store.Records.PositionId, 1);
        var foundLocation = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(location, now)));
        Assert.Equal(location, Assert.IsType<ResolvedRecordContext.LocationRevision>(foundLocation.Resource.RecordContext).Reference);
        var foundPosition = Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(position, now)));
        Assert.Equal(position, Assert.IsType<ResolvedRecordContext.PositionRevision>(foundPosition.Resource.RecordContext).Revision.Reference);
        ResourceReference[] wrong = [location with { TerminalId = data.OtherTerminalId }, location with { RevisionNumber = 999 },
            location with { LocationId = Guid.NewGuid() }, position with { TerminalId = data.OtherTerminalId }, position with { RevisionNumber = 999 },
            position with { PositionId = data.LocationId }, new ResourceReference.Location(data.LocationId), new ResourceReference.FunctionalPosition(store.Records.PositionId)];
        foreach (var reference in wrong) Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(reference, now)));
        var firstLocation = await context.LocationRevisions.SingleAsync(r => r.TerminalId == location.TerminalId && r.LocationId == location.LocationId && r.RevisionNumber == 1);
        var firstPosition = await context.FunctionalPositionRevisions.SingleAsync(r => r.TerminalId == position.TerminalId && r.PositionId == position.PositionId && r.RevisionNumber == 1);
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(location, firstLocation.RecordedAtUtc.AddTicks(-10))));
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(History(position, firstPosition.RecordedAtUtc.AddTicks(-10))));
        Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(History(new ResourceReference.Terminal(data.TerminalId), now)));
    }

    [Fact]
    public async Task SameGuidInDifferentTablesNeverCombinesScopes()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await AddLocationAsync(store, "Synthetic other-kind location", terminal: data.OtherTerminalId, id: data.AssetId);
        await AddPositionAsync(store, id: data.AssetId, terminal: data.OtherTerminalId);
        await MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
        {
            await using var command = RecordAuditTestStore.InsertTerminal(connection, data.AssetId);
            await command.ExecuteNonQueryAsync();
        });
        await using var context = Context(store.ConnectionString);
        var resolver = new PostgresResourceResolver(context);
        Assert.Equal(data.TerminalId, Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(new ResourceReference.PhysicalAsset(data.AssetId)))).Resource.TerminalId);
        foreach (var reference in new ResourceReference[] { new ResourceReference.Location(data.AssetId), new ResourceReference.FunctionalPosition(data.AssetId) })
        {
            Assert.Equal(data.OtherTerminalId, Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(reference))).Resource.TerminalId);
            Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(Current(reference, data.TerminalId)));
        }
        Assert.Equal(data.AssetId, Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(new ResourceReference.Terminal(data.AssetId)))).Resource.TerminalId);
        Assert.IsType<ResourceResolution.Missing>(await resolver.ResolveAsync(Current(new ResourceReference.AssetInstallation(data.AssetId))));
        Assert.IsType<ResourceResolution.ContextMismatch>(await resolver.ResolveAsync(Current(new ResourceReference.Terminal(data.AssetId), asset: data.AssetId)));
    }

    [Theory]
    [InlineData("duplicate")]
    [InlineData("missing-location")]
    [InlineData("missing-position")]
    [InlineData("cycle-opening")]
    [InlineData("cycle-current")]
    [InlineData("unpaired-position")]
    [InlineData("invalid-tree")]
    [InlineData("error")]
    [InlineData("cancel")]
    public async Task ControlledUnexpectedReaderResultsFailClosedWithoutChangingAnyConstraint(string mode)
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var asset = new ResourceReference.PhysicalAsset(store.Records.Installations.AssetId);
        // Only command results in this test context are altered. The PostgreSQL tables/constraints/triggers stay intact.
        {
            await using var context = Context(store.ConnectionString, new ControlledReader(mode));
            var resolver = new PostgresResourceResolver(context);
            if (mode == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync(Current(asset)));
            else
            {
                var result = await resolver.ResolveAsync(Current(asset));
                if (mode == "duplicate")
                {
                    Assert.IsType<ResourceResolution.MultipleOpenInstallations>(result);
                    Assert.IsType<ResourceResolution.BrokenRequiredReference>(await resolver.ResolveAsync(History(asset, await DatabaseNowAsync(context))));
                }
                else if (mode == "error")
                {
                    Assert.IsType<ResourceResolution.Unavailable>(result);
                    Assert.DoesNotContain("synthetic-private", result.ToString(), StringComparison.Ordinal);
                }
                else Assert.IsType<ResourceResolution.BrokenRequiredReference>(result);
            }
        }
        await using var normal = Context(store.ConnectionString);
        Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(normal).ResolveAsync(Current(asset)));
        Assert.Equal(1, await normal.AssetInstallations.CountAsync(r => r.AssetId == asset.AssetId && r.ClosedRecordedAtUtc == null));
    }

    [Fact]
    public async Task RealUniqueAndFkConstraintsRemainActiveAndResolverUsesOnlyItsOwnReadonlySnapshot()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        await using (var connection = await store.OpenAsync())
        {
            await using var index = new NpgsqlCommand("""
                SELECT i.indisunique AND pg_get_expr(i.indpred,i.indrelid)='("ClosedRecordedAtUtc" IS NULL)'
                FROM pg_index i JOIN pg_class c ON c.oid=i.indexrelid
                WHERE c.relname='UX_AssetInstallations_OneOpenPerAsset' AND c.relnamespace='maintenance'::regnamespace
                """, connection);
            Assert.Equal(true, await index.ExecuteScalarAsync());
            await using var constraints = new NpgsqlCommand("""
                SELECT count(*) FROM pg_constraint WHERE conrelid='maintenance."AssetInstallations"'::regclass AND contype='f' AND convalidated
                """, connection);
            Assert.Equal(4L, await constraints.ExecuteScalarAsync());
        }
        var error = await Assert.ThrowsAsync<PostgresException>(() => InstallAsync(store, data.AssetId, data.LocationId));
        Assert.Equal("23505", error.SqlState);
        var observer = new SnapshotObserver();
        await using var context = Context(store.ConnectionString, observer);
        var resolver = new PostgresResourceResolver(context);
        Assert.IsType<ResourceResolution.Found>(await resolver.ResolveAsync(Current(new ResourceReference.PhysicalAsset(data.AssetId))));
        Assert.True(observer.ReadOnly);
        Assert.Equal(IsolationLevel.RepeatableRead, observer.Isolation);
        Assert.Null(context.Database.CurrentTransaction);
        await using var outer = await context.Database.BeginTransactionAsync();
        Assert.IsType<ResourceResolution.Unavailable>(await resolver.ResolveAsync(Current(new ResourceReference.Terminal(data.TerminalId))));
        Assert.Same(outer, context.Database.CurrentTransaction);
        await outer.RollbackAsync();
    }

    [Fact]
    public async Task OptionalPositionStaysAbsentAndRuntimeCannotUseTheResolverAsAReadBypass()
    {
        await using var store = await AuthorityTestStore.CreateAsync(database.ConnectionString);
        var data = store.Records.Installations;
        var asset = await AddAssetAsync(store);
        await InstallAsync(store, asset, data.LocationId);
        await using var context = Context(store.ConnectionString);
        var found = Assert.IsType<ResourceResolution.Found>(await new PostgresResourceResolver(context).ResolveAsync(Current(new ResourceReference.PhysicalAsset(asset))));
        Assert.Null(Assert.IsType<ResolvedRecordContext.InstallationOpening>(found.Resource.RecordContext).Position);
        await using var runtime = Context(HistoryTestEnvironment.ApiRuntimeConnection(store.ConnectionString));
        Assert.IsType<ResourceResolution.Unavailable>(await new PostgresResourceResolver(runtime).ResolveAsync(Current(new ResourceReference.Terminal(data.TerminalId))));
        await using var connection = await store.OpenAsync();
        await using var permissions = new NpgsqlCommand("""
            SELECT bool_and(NOT has_table_privilege('mega_app_runtime',c.oid,'SELECT'))
            FROM pg_class c WHERE c.relnamespace='maintenance'::regnamespace
                AND c.relname IN ('Terminals','Locations','FunctionalPositions','PhysicalAssets','AssetInstallations','LocationRevisions','FunctionalPositionRevisions')
            """, connection);
        Assert.Equal(true, await permissions.ExecuteScalarAsync());
    }

    private static MaintenanceContext Context(string connection, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<MaintenanceContext>().UseNpgsql(connection).AddInterceptors(interceptors).Options);
    private static ResourceResolutionRequest Current(ResourceReference reference, Guid? terminal = null, Guid? asset = null) => new(new AuthorizationTarget.Current(reference), terminal, asset);
    private static ResourceResolutionRequest History(ResourceReference reference, DateTime asOf) => new(new AuthorizationTarget.HistoricalSnapshot(reference, new DateTimeOffset(asOf)));
    private static Task<DateTime> DatabaseNowAsync(MaintenanceContext context) => context.Database.SqlQueryRaw<DateTime>("SELECT clock_timestamp() AS \"Value\"").SingleAsync();

    private static async Task MutateAsync(AuthorityTestStore store, IsolationLevel isolation, Func<NpgsqlConnection, Task> action)
    {
        await using var connection = await store.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync(isolation);
        await store.Records.BeginActorAsync(connection);
        await action(connection);
        await transaction.CommitAsync();
    }
    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }
    private static async Task<Guid> AddLocationAsync(AuthorityTestStore store, string name, Guid? parent = null, Guid? terminal = null, Guid? id = null)
    {
        var created = id ?? Guid.NewGuid();
        await MutateAsync(store, IsolationLevel.Serializable, connection => ExecuteAsync(connection, """
            INSERT INTO maintenance."Locations"("Id","TerminalId","ParentId","DisplayName","CreatedAtUtc") VALUES(@id,@terminal,@parent,@name,clock_timestamp())
            """, ("id", created), ("terminal", terminal ?? store.TerminalId), ("parent", parent is { } value ? value : DBNull.Value), ("name", name)));
        return created;
    }
    private static async Task<Guid> AddPositionAsync(AuthorityTestStore store, Guid? id = null, Guid? terminal = null, string? tag = null)
    {
        var created = id ?? Guid.NewGuid();
        await MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
        {
            await using var header = store.Records.Installations.Positions.Header(connection, created, terminal);
            await header.ExecuteNonQueryAsync();
            await using var revision = store.Records.Installations.Positions.Revision(connection, created, terminal: terminal, tag: tag);
            await revision.ExecuteNonQueryAsync();
        });
        return created;
    }
    private static async Task<Guid> AddAssetAsync(AuthorityTestStore store)
    {
        var id = Guid.NewGuid();
        await MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
        {
            await using var command = AssetTestStore.InsertCommand(connection, id);
            await command.ExecuteNonQueryAsync();
        });
        return id;
    }
    private static async Task<Guid> InstallAsync(AuthorityTestStore store, Guid asset, Guid location, Guid? position = null)
    {
        Guid id = default;
        await MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
        {
            await using var command = store.Records.Installations.OpenCommand(connection, asset, location: location, position: position);
            id = Assert.IsType<Guid>(await command.ExecuteScalarAsync());
        });
        return id;
    }
    private static Task CloseAsync(AuthorityTestStore store, Guid asset, Guid installation) => MutateAsync(store, IsolationLevel.ReadCommitted, async connection =>
    {
        await using var command = InstallationTestStore.CloseCommand(connection, asset, installation);
        await command.ExecuteNonQueryAsync();
    });

    private sealed class ControlledReader(string mode, ResourceReference.LocationRevision? locationReplacement = null,
        ResourceReference.PositionRevision? positionReplacement = null, long? replacementTreeVersion = null) : DbCommandInterceptor
    {
        private int openingLocationReads;
        internal Exception? Failure { get; private set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (mode == "current-tree-unavailable" && command.CommandText.Contains("C1-B.2 current location", StringComparison.Ordinal))
                throw new InvalidOperationException("Historical opening must not follow current parents.");
            if (command.CommandText.Contains("C1-B.2 installations", StringComparison.Ordinal))
            {
                if (mode == "error") throw new InvalidOperationException("synthetic-private-database-error");
                if (mode == "cancel") throw new OperationCanceledException(cancellationToken);
            }
            return ValueTask.FromResult(result);
        }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText;
            var installation = sql.Contains("C1-B.2 installations", StringComparison.Ordinal);
            var openingLocation = sql.Contains("C1-B.2 opening location", StringComparison.Ordinal);
            var openingPosition = sql.Contains("C1-B.2 opening position", StringComparison.Ordinal);
            var currentLocation = sql.Contains("C1-B.2 current location", StringComparison.Ordinal);
            var directLocation = mode.StartsWith("direct-location-", StringComparison.Ordinal) && sql.Contains("FROM maintenance.\"LocationRevisions\"", StringComparison.Ordinal);
            var directPosition = mode.StartsWith("direct-position-", StringComparison.Ordinal) && sql.Contains("FROM maintenance.\"FunctionalPositionRevisions\"", StringComparison.Ordinal);
            if (openingLocation) openingLocationReads++;
            if ((mode == "missing-location" && openingLocation) || (mode == "missing-position" && openingPosition)
                || (mode == "missing-ancestor" && openingLocation && openingLocationReads == 2))
            {
                var empty = new DataTable();
                empty.Load(result);
                empty.Clear(); // Preserve the real PostgreSQL result schema; only its rows are absent.
                await result.DisposeAsync();
                return empty.CreateDataReader();
            }
            if ((installation && mode is "duplicate" or "unpaired-position" or "invalid-tree")
                || (openingLocation && mode == "cycle-opening") || (currentLocation && mode == "cycle-current")
                || (openingPosition && mode is "wrong-position-revision" or "wrong-position-id" or "wrong-position-terminal")
                || (openingLocation && mode.StartsWith("opening-", StringComparison.Ordinal)) || directLocation || directPosition)
            {
                var table = new DataTable();
                table.Load(result);
                await result.DisposeAsync();
                // Npgsql marks generated/immutable columns read-only in schema metadata. Only this
                // in-memory result is made writable; PostgreSQL guards are never changed.
                foreach (DataColumn column in table.Columns) column.ReadOnly = false;
                try
                {
                    if (mode == "duplicate") table.Rows.Add((object[])table.Rows[0].ItemArray.Clone());
                    else if (mode == "unpaired-position") table.Rows[0]["PositionRevisionNumber"] = DBNull.Value;
                    else if (mode == "invalid-tree") table.Rows[0]["OpenedTreeVersion"] = 0L;
                    else if (mode == "wrong-position-revision") table.Rows[0]["RevisionNumber"] = 999L;
                    else if (mode == "wrong-position-id") table.Rows[0]["PositionId"] = Guid.NewGuid();
                    else if (mode == "wrong-position-terminal") table.Rows[0]["TerminalId"] = Guid.NewGuid();
                    else if (mode == "opening-tree") table.Rows[0]["TreeVersion"] = replacementTreeVersion!.Value;
                    else if (mode.EndsWith("-revision", StringComparison.Ordinal)) table.Rows[0]["RevisionNumber"] = 999L;
                    else if (mode is "opening-id" or "opening-terminal" || directLocation)
                    {
                        table.Rows[0]["LocationId"] = locationReplacement!.LocationId;
                        table.Rows[0]["TerminalId"] = locationReplacement.TerminalId;
                        table.Rows[0]["TreeVersion"] = 1L;
                        table.Rows[0]["RevisionNumber"] = 1L;
                    }
                    else if (directPosition)
                    {
                        table.Rows[0]["PositionId"] = positionReplacement!.PositionId;
                        table.Rows[0]["TerminalId"] = positionReplacement.TerminalId;
                        table.Rows[0]["RevisionNumber"] = 1L;
                    }
                    else table.Rows[0]["ParentId"] = table.Rows[0][openingLocation ? "LocationId" : "Id"];
                }
                catch (Exception exception)
                {
                    Failure = exception;
                    throw;
                }
                return table.CreateDataReader();
            }
            return result;
        }
    }

    private sealed class CancelAfterRead(string boundary, CancellationTokenSource source) : DbCommandInterceptor
    {
        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            if ((boundary == "clock" && command.CommandText.Contains("clock_timestamp", StringComparison.Ordinal))
                || (boundary == "mismatch" && command.CommandText.Contains("FROM maintenance.\"Terminals\"", StringComparison.Ordinal)))
                source.Cancel();
            return result;
        }
    }

    private sealed class CancelAfterCommit(CancellationTokenSource source) : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            source.Cancel();
            return Task.CompletedTask;
        }
    }

    // Test-only composition with a real DB resource and NO grant, association or relationship proof.
    private sealed class ResourceOnlyEvidence(TypedAuthorizationRequest bound, ResourceResolution resolution) : IOperationCatalog, IAuthorizationEvidenceReader
    {
        public Task<OperationDefinition?> FindAsync(OperationKey operation, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var historical = bound.Target is AuthorizationTarget.HistoricalSnapshot;
            OperationDefinition? definition = operation == bound.Operation
                ? new(operation, bound.Account.AccountKind, ResourceVisibility.SharedPhysical, historical ? ResourceAccessMode.Historical : ResourceAccessMode.Current)
                {
                    TypedMetadata = new(AuthorityResourceKind.PhysicalAsset,
                        historical ? AuthorizationTargetKind.HistoricalSnapshot : AuthorizationTargetKind.Current,
                        historical ? AuthorityProjection.HistoricalInventorySnapshot : AuthorityProjection.CurrentInventory)
                } : null;
            return Task.FromResult(definition);
        }
        public Task<AuthorizationEvidence?> ReadAsync(Guid userId, Guid resourceId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("No untyped resource fallback.");
        public Task<TypedAuthorizationEvidence?> ReadTypedAsync(TypedAuthorizationRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<TypedAuthorizationEvidence?>(request == bound ? new(request, resolution, []) : null);
        }
    }

    private sealed class SnapshotObserver : DbCommandInterceptor
    {
        internal bool ReadOnly { get; private set; }
        internal IsolationLevel Isolation { get; private set; }
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.Transaction is NpgsqlTransaction transaction)
            {
                Isolation = transaction.IsolationLevel;
                await using var inspect = new NpgsqlCommand("SHOW transaction_read_only", (NpgsqlConnection)command.Connection!, transaction);
                ReadOnly = Equals("on", await inspect.ExecuteScalarAsync(cancellationToken));
            }
            return result;
        }
    }
}
