using System.Data;
using System.Data.Common;
using System.Text.Json;
using MegaMaintenance.Application.Authorization;
using MegaMaintenance.Domain.Authorization;
using MegaMaintenance.Infrastructure.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class ScopedInventoryQueryTests(IdentityDatabaseFixture database)
{
    private static readonly string[] CurrentColumns = ["AssetId", "DisplayName", "LocationId", "LocationIds", "LocationNames", "PositionDisplayName", "PositionTagNumber"];
    [Fact]
    public async Task DetailListCountSearchDistinctAndParentShareOneAuthorizedRowSet()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        var visible = await data.AddAssetAsync("Synthetic visible pump");
        var secret = await data.AddAssetAsync("Synthetic forbidden motor", data.OtherTerminalId);
        var trace = new QueryTrace();
        await using var context = data.Context(trace);
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        var list = await queries.ReadAsync(data.Request());
        Assert.Equal(InventoryReadOutcome.Success, list.Outcome);
        Assert.Equal(2, list.Items.Length);
        Assert.Contains(list.Items.OfType<InventoryItem.Current>(), r => r.AssetId == visible);
        Assert.DoesNotContain(list.Items.OfType<InventoryItem.Current>(), r => r.AssetId == secret);
        Assert.Equal(2, (await queries.ReadAsync(data.Request(InventoryReadKind.Count))).Count);
        Assert.Single((await queries.ReadAsync(data.Request(InventoryReadKind.Detail, new(AssetId: visible)))).Items);
        var hidden = await queries.ReadAsync(data.Request(InventoryReadKind.Detail, new(AssetId: secret)));
        var missing = await queries.ReadAsync(data.Request(InventoryReadKind.Detail, new(AssetId: Guid.NewGuid())));
        Assert.Equal(InventoryReadOutcome.NotFound, hidden.Outcome);
        Assert.Equal(JsonSerializer.Serialize(hidden), JsonSerializer.Serialize(missing));
        Assert.Empty((await queries.ReadAsync(data.Request(InventoryReadKind.Search, new(Search: "forbidden")))).Items);
        Assert.Single((await queries.ReadAsync(data.Request(InventoryReadKind.Search, new(Search: "visible")))).Items);
        var distinct = await queries.ReadAsync(data.Request(InventoryReadKind.Distinct));
        Assert.True(distinct.Outcome == InventoryReadOutcome.Success, trace.Failure?.Message);
        Assert.Contains("Synthetic visible pump", distinct.Values);
        Assert.DoesNotContain("Synthetic forbidden motor", distinct.Values);
        Assert.Empty((await queries.ReadAsync(data.Request(filter: new(TerminalId: data.OtherTerminalId)))).Items);
        Assert.Equal(0, (await queries.ReadAsync(data.Request(InventoryReadKind.Count, new(TerminalId: data.OtherTerminalId)))).Count);
        var before = trace.InventoryCommands;
        Assert.Equal(InventoryReadOutcome.NotFound, (await queries.ReadAsync(data.Request(parent: data.OtherTerminalId))).Outcome);
        Assert.Equal(before, trace.InventoryCommands);
        Assert.Equal(InventoryReadOutcome.NotFound, (await queries.ReadAsync(data.Request(parent: Guid.NewGuid()))).Outcome);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task UnauthorizedInsertsCannotChangeCountSearchDistinctOrKeysetBoundaries()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.CloseAsync(data.AssetId, data.InstallationId);
        var first = new Guid("00000001-0000-0000-0000-000000000001");
        var second = new Guid("00000002-0000-0000-0000-000000000001");
        var third = new Guid("00000003-0000-0000-0000-000000000001");
        await data.AddAssetAsync("Same synthetic name", id: third);
        await data.AddAssetAsync("Same synthetic name", id: first);
        await data.AddAssetAsync("Same synthetic name", id: second);
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        var request = data.Request(InventoryReadKind.Page) with { PageSize = 2 };
        var page = await queries.ReadAsync(request);
        Assert.Equal(new[] { first, second }, page.Items.OfType<InventoryItem.Current>().Select(r => r.AssetId));
        Assert.NotNull(page.NextCursor);
        var countBefore = await queries.ReadAsync(data.Request(InventoryReadKind.Count));
        var distinctBefore = await queries.ReadAsync(data.Request(InventoryReadKind.Distinct));
        await data.AddAssetAsync("AAAA forbidden before boundary", data.OtherTerminalId);
        await data.AddAssetAsync("Same synthetic name", data.OtherTerminalId, id: new("00000001-0000-0000-0000-000000000002"));
        var repeated = await queries.ReadAsync(request);
        Assert.Equal(JsonSerializer.Serialize(page), JsonSerializer.Serialize(repeated));
        Assert.Equal(countBefore.Count, (await queries.ReadAsync(data.Request(InventoryReadKind.Count))).Count);
        Assert.Equal(distinctBefore.Values.ToArray(), (await queries.ReadAsync(data.Request(InventoryReadKind.Distinct))).Values.ToArray());
        var next = await queries.ReadAsync(request with { Cursor = page.NextCursor });
        Assert.Equal(third, Assert.Single(next.Items.OfType<InventoryItem.Current>()).AssetId);
        Assert.Null(next.NextCursor);
    }

    [Fact]
    public async Task CompletePathsDoNotDuplicateAssetsAndSingleRecordNeverExpandsTheTerminal()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        var allowed = await data.AddAssetAsync("Synthetic one record");
        await data.AddAssetAsync("Synthetic neighboring record");
        var full = data.Paths[0];
        var exact = full with { PermissionGrant = full.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(allowed)) } };
        data.Paths = [exact, exact];
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        Assert.Equal(1, (await queries.ReadAsync(data.Request(InventoryReadKind.Count))).Count);
        Assert.Equal(allowed, Assert.Single((await queries.ReadAsync(data.Request())).Items.OfType<InventoryItem.Current>()).AssetId);
        data.Paths = [full, full];
        Assert.Equal(3, (await queries.ReadAsync(data.Request(InventoryReadKind.Count))).Count);
        data.Paths = [full with { Relationship = null }, full with { PermissionGrant = full.PermissionGrant with { TerminalGrantId = Guid.NewGuid() } }];
        Assert.Equal(InventoryReadOutcome.Denied, (await queries.ReadAsync(data.Request())).Outcome);
    }

    [Fact]
    public async Task TwoOrganizationsSharingOneTerminalKeepTheirGrantPathsSeparate()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        var otherOrganization = Guid.NewGuid();
        var otherAccount = await data.Store.CreateAccountAsync();
        Guid otherAssociation = default;
        await data.MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await using var insert = new NpgsqlCommand("""
                INSERT INTO maintenance."Organizations"("Id","DisplayName","CreatedAtUtc")
                VALUES(@id,'Synthetic shared organization',clock_timestamp())
                """, connection);
            insert.Parameters.AddWithValue("id", otherOrganization);
            await insert.ExecuteNonQueryAsync();
            await HistoryTestSupport.ExecuteAsync(connection, "SET LOCAL ROLE mega_record_audit_writer");
            otherAssociation = await data.Store.AssociationAsync(connection, otherOrganization);
            await AuthorityTestStore.MembershipAsync(connection, otherAccount, otherOrganization);
        });

        var otherAsset = await data.AddAssetAsync("Synthetic second shared asset");
        var pathX = data.Paths[0];
        pathX = pathX with { PermissionGrant = pathX.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(data.AssetId)) } };
        var pathY = data.CompleteSyntheticPath(otherAssociation, otherOrganization, otherAccount);
        pathY = pathY with { PermissionGrant = pathY.PermissionGrant with { Selector = new PermissionSelector.SingleRecord(new ResourceReference.PhysicalAsset(otherAsset)) } };
        var requestX = data.Request(parent: data.TerminalId);
        var requestY = requestX with { Account = requestX.Account with { UserId = otherAccount }, SessionId = Guid.NewGuid() };
        var trace = new QueryTrace();
        await using var observed = data.Context(trace);
        var queries = new PostgresScopedInventoryQueries(observed, data.Engine());
        data.Paths = [pathX, pathY];
        Assert.Equal(data.AssetId, Assert.IsType<InventoryItem.Current>(Assert.Single((await queries.ReadAsync(requestX)).Items)).AssetId);
        Assert.Equal(otherAsset, Assert.IsType<InventoryItem.Current>(Assert.Single((await queries.ReadAsync(requestY)).Items)).AssetId);

        var before = trace.InventoryCommands;
        data.Paths = [pathX with { PermissionGrant = pathY.PermissionGrant }, pathY];
        Assert.Equal(InventoryReadOutcome.NotFound, (await queries.ReadAsync(requestX)).Outcome);
        data.Paths = [pathX with { Relationship = pathY.Relationship }, pathY];
        Assert.Equal(InventoryReadOutcome.NotFound, (await queries.ReadAsync(requestX)).Outcome);
        Assert.Equal(before, trace.InventoryCommands);
    }

    [Fact]
    public async Task CustomerDtoAndActualSqlProjectionContainOnlyApprovedFields()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.AddAssetAsync("Synthetic projected asset", position: data.PositionId);
        var trace = new QueryTrace();
        await using var context = data.Context(trace);
        var result = await new PostgresScopedInventoryQueries(context, data.Engine()).ReadAsync(data.Request());
        Assert.Equal(InventoryReadOutcome.Success, result.Outcome);
        Assert.Equal(CurrentColumns, trace.ProjectionColumns);
        var json = JsonSerializer.Serialize(result.Items.Select(r => (InventoryItem.Current)r));
        foreach (var forbidden in new[] { "Synthetic-hidden-serial", "SerialNumber", "SerialNumberPresence", "CreatedAtUtc", "OpenedRecordedAtUtc", "ClosedRecordedAtUtc", "InstallationNumber", "Correlation", "Grant", "Permission", "InternalNote" })
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CurrentProjectionUsesCurrentTreeAndTagWhileHistoricalProjectionUsesOpeningPins()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        var asOf = await data.DatabaseNowAsync();
        var newParent = await data.AddLocationAsync("Synthetic future parent");
        await data.MutateAsync(IsolationLevel.Serializable, async connection =>
        {
            await using var update = new Npgsql.NpgsqlCommand("""
                UPDATE maintenance."Locations" SET "DisplayName"=@name,"ParentId"=@parent WHERE "Id"=@id
                """, connection);
            update.Parameters.AddWithValue("name", "Synthetic future leaf");
            update.Parameters.AddWithValue("parent", newParent);
            update.Parameters.AddWithValue("id", data.LocationId);
            await update.ExecuteNonQueryAsync();
        });
        await data.MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await using var revision = data.Store.Records.Installations.Positions.Revision(connection, data.PositionId, 2, 1,
                "Synthetic future position", "Synthetic future tag");
            await revision.ExecuteNonQueryAsync();
        });
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        var current = Assert.Single((await queries.ReadAsync(data.Request())).Items.OfType<InventoryItem.Current>());
        Assert.Equal("Synthetic future tag", current.PositionTagNumber);
        Assert.Equal(newParent, current.LocationPath[0].LocationId);
        Assert.Equal("Synthetic future leaf", current.LocationPath[1].DisplayName);
        data.UseHistory(asOf);
        var historical = Assert.Single((await queries.ReadAsync(data.Request(asOf: asOf))).Items.OfType<InventoryItem.Historical>());
        Assert.Equal(data.InstallationId, historical.InstallationId);
        Assert.Equal("Synthetic initial location", Assert.Single(historical.OpeningLocationPath).DisplayName);
        Assert.Null(historical.OpeningPositionTagNumber);
        var json = JsonSerializer.Serialize(historical);
        foreach (var forbidden in new[] { "future", "RecordedAtUtc", "InstallationNumber", "IsOpen", "RevisionNumber", "TreeVersion" })
            Assert.DoesNotContain(forbidden, json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SyntheticHistoricalPathSelectsHalfOpenInstallationPeriodsAndNeverTheCurrentReplacement()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await using var context = data.Context();
        await data.CloseAsync(data.AssetId, data.InstallationId);
        var old = await context.AssetInstallations.AsNoTracking().SingleAsync(r => r.Id == data.InstallationId);
        var nextLocation = await data.AddLocationAsync("Synthetic next installation");
        Guid nextId = default;
        await data.MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await using var command = data.Store.Records.Installations.OpenCommand(connection, data.AssetId, location: nextLocation);
            nextId = (Guid)(await command.ExecuteScalarAsync())!;
        });
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        foreach (var instant in new[] { old.OpenedRecordedAtUtc, old.OpenedRecordedAtUtc.AddTicks((old.ClosedRecordedAtUtc!.Value.Ticks - old.OpenedRecordedAtUtc.Ticks) / 2) })
        {
            data.UseHistory(new(instant));
            var item = Assert.Single((await queries.ReadAsync(data.Request(asOf: new(instant)))).Items.OfType<InventoryItem.Historical>());
            Assert.Equal(data.InstallationId, item.InstallationId);
            Assert.Equal(data.LocationId, item.LocationId);
        }
        foreach (var instant in new[] { old.OpenedRecordedAtUtc.AddTicks(-10), old.ClosedRecordedAtUtc!.Value })
        {
            data.UseHistory(new(instant));
            Assert.Empty((await queries.ReadAsync(data.Request(asOf: new(instant)))).Items);
            Assert.Equal(0, (await queries.ReadAsync(data.Request(InventoryReadKind.Count, asOf: new(instant)))).Count);
        }
        var next = await context.AssetInstallations.AsNoTracking().SingleAsync(r => r.Id == nextId);
        data.UseHistory(new(next.OpenedRecordedAtUtc));
        Assert.Equal(nextId, Assert.Single((await queries.ReadAsync(data.Request(asOf: new(next.OpenedRecordedAtUtc)))).Items.OfType<InventoryItem.Historical>()).InstallationId);
    }

    [Fact]
    public async Task BrokenLatestOpeningRevisionCannotFallBackToAnEarlierValidRevision()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.MutateAsync(IsolationLevel.Serializable, async connection =>
        {
            await using var command = new Npgsql.NpgsqlCommand("UPDATE maintenance.\"Locations\" SET \"DisplayName\"=@name WHERE \"Id\"=@id", connection);
            command.Parameters.AddWithValue("name", "Synthetic pinned revision two");
            command.Parameters.AddWithValue("id", data.LocationId);
            await command.ExecuteNonQueryAsync();
        });
        await using var normal = data.Context();
        var changedTree = await normal.LocationRevisions.Where(r => r.LocationId == data.LocationId && r.RevisionNumber == 2).Select(r => r.TreeVersion).SingleAsync();
        await data.AddLocationAsync("Synthetic later tree group");
        await data.CloseAsync(data.AssetId, data.InstallationId);
        await data.MutateAsync(IsolationLevel.ReadCommitted, async connection =>
        {
            await using var command = data.Store.Records.Installations.OpenCommand(connection, data.AssetId);
            await command.ExecuteScalarAsync();
        });
        var asOf = await data.DatabaseNowAsync();
        data.UseHistory(asOf);
        Assert.Equal(InventoryReadOutcome.Success, (await new PostgresScopedInventoryQueries(normal, data.Engine()).ReadAsync(data.Request(asOf: asOf))).Outcome);
        var trace = new QueryTrace();
        await using var broken = data.Context(new HiddenHistoryCut(changedTree), trace);
        var result = await new PostgresScopedInventoryQueries(broken, data.Engine()).ReadAsync(data.Request(asOf: asOf));
        Assert.Null(trace.Failure); // Must be an integrity result, not a broken test query.
        Assert.True(trace.InventoryCommands > 0);
        Assert.Equal(InventoryReadOutcome.Unavailable, result.Outcome);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task EveryAllowedSortUsesStableUuidTiesAndBoundedKeysets()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.CloseAsync(data.AssetId, data.InstallationId);
        var one = new Guid("00000001-0000-0000-0000-000000000001");
        var two = new Guid("00000002-0000-0000-0000-000000000001");
        var three = new Guid("00000003-0000-0000-0000-000000000001");
        await data.AddAssetAsync("Z", id: one);
        await data.AddAssetAsync("A", id: two);
        await data.AddAssetAsync("A", id: three);
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        foreach (var sort in Enum.GetValues<InventorySort>())
        {
            Guid[] expected = sort switch
            {
                InventorySort.AssetIdAscending => [one, two, three],
                InventorySort.AssetIdDescending => [three, two, one],
                InventorySort.DisplayNameAscending => [two, three, one],
                _ => [one, three, two]
            };
            var request = data.Request(InventoryReadKind.Page) with { PageSize = 1, Sort = sort };
            var actual = new List<Guid>();
            for (var index = 0; index < 3; index++)
            {
                var page = await queries.ReadAsync(request);
                actual.Add(Assert.Single(page.Items.OfType<InventoryItem.Current>()).AssetId);
                Assert.Equal(index < 2, page.NextCursor is not null);
                request = request with { Cursor = page.NextCursor };
            }
            Assert.Equal(expected, actual);
        }
        Assert.Equal(3, (await queries.ReadAsync(data.Request(InventoryReadKind.Page) with { PageSize = 100 })).Items.Length);
    }

    [Fact]
    public async Task CursorCannotBeReboundAndEveryNextPageReadsAuthorityAgain()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.AddAssetAsync("Synthetic next page");
        var trace = new QueryTrace();
        await using var context = data.Context(trace);
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        var request = data.Request(InventoryReadKind.Page) with { PageSize = 1 };
        var cursor = (await queries.ReadAsync(request)).NextCursor!;
        Assert.NotNull(cursor);
        request = request with { Cursor = cursor };
        InventoryQueryRequest[] rebindings = [
            request with { Account = request.Account with { UserId = Guid.NewGuid() } },
            request with { SessionId = Guid.NewGuid() },
            request with { Operation = new("personnel.inventory.read") },
            request with { Filter = new(TerminalId: data.OtherTerminalId) },
            request with { ParentTerminalId = data.OtherTerminalId },
            request with { Sort = InventorySort.AssetIdDescending },
            request with { AsOfUtc = DateTimeOffset.UtcNow.AddMinutes(-1), ParentTerminalId = data.TerminalId },
            request with { Cursor = cursor with { PolicyVersion = cursor.PolicyVersion + 1 } },
            request with { Cursor = cursor with { FilterHash = "synthetic-tampered-filter" } }
        ];
        var before = trace.InventoryCommands;
        foreach (var rebound in rebindings)
            Assert.Equal(InventoryReadOutcome.InvalidRequest, (await queries.ReadAsync(rebound)).Outcome);
        Assert.Equal(before, trace.InventoryCommands);
        data.Paths = [data.Paths[0] with { Relationship = null }];
        Assert.Equal(InventoryReadOutcome.Denied, (await queries.ReadAsync(request)).Outcome);
        Assert.Equal(before, trace.InventoryCommands);
    }

    [Fact]
    public async Task EveryDistinctDimensionAndChildFilterStaysInsideAuthorizedRows()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.AddAssetAsync("Synthetic other terminal text", data.OtherTerminalId);
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        foreach (var field in Enum.GetValues<InventoryDistinctField>())
        {
            var result = await queries.ReadAsync(data.Request(InventoryReadKind.Distinct) with { DistinctField = field });
            Assert.Equal(InventoryReadOutcome.Success, result.Outcome);
            Assert.Single(result.Values);
            Assert.DoesNotContain("Synthetic other terminal text", result.Values);
        }
        Assert.Empty((await queries.ReadAsync(data.Request(filter: new(LocationId: data.OtherLocationId)))).Items);
        Assert.Empty((await queries.ReadAsync(data.Request(filter: new(PositionId: Guid.NewGuid())))).Items);
        Assert.Empty((await queries.ReadAsync(data.Request(InventoryReadKind.Search, new(Search: "%' OR TRUE --")))).Items);
        Assert.Equal(InventoryReadOutcome.NotFound,
            (await queries.ReadAsync(data.Request(InventoryReadKind.Detail, new(AssetId: Guid.NewGuid()), parent: data.TerminalId))).Outcome);
    }

    [Fact]
    public async Task DistinctValuesDoNotUseTheInventoryPageLimit()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await data.AddAssetAsync("A synthetic visible value");
        await data.AddAssetAsync("B synthetic visible value");
        await data.AddAssetAsync("A synthetic hidden value", data.OtherTerminalId);
        await using var context = data.Context();
        var queries = new PostgresScopedInventoryQueries(context, data.Engine());
        var request = data.Request(InventoryReadKind.Distinct) with { PageSize = 1 };

        var result = await queries.ReadAsync(request);

        Assert.Equal(InventoryReadOutcome.Success, result.Outcome);
        Assert.Contains("A synthetic visible value", result.Values);
        Assert.Contains("B synthetic visible value", result.Values);
        Assert.DoesNotContain("A synthetic hidden value", result.Values);
        Assert.Null(result.NextCursor);
    }

    [Fact]
    public async Task MissingRelationshipOrSourceCannotBeReplacedByActualAssociationCreationAudit()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await using var context = data.Context();
        var association = await context.OrganizationTerminalAssociations.SingleAsync();
        Assert.NotEqual(Guid.Empty, association.SourceEvidenceReference);
        var full = data.Paths[0];
        var trace = new QueryTrace();
        await using var observed = data.Context(trace);
        var queries = new PostgresScopedInventoryQueries(observed, data.Engine());
        foreach (var path in new[] { full with { Relationship = null }, full with { Source = null },
            full with { Source = full.Source! with { State = AuthoritySourceState.Unverified } } })
        {
            data.Paths = [path];
            Assert.Equal(InventoryReadOutcome.Denied, (await queries.ReadAsync(data.Request())).Outcome);
        }
        Assert.Equal(0, trace.InventoryCommands);
        data.MissingEvidence = true;
        Assert.Equal(InventoryReadOutcome.Unavailable, (await queries.ReadAsync(data.Request())).Outcome);
        data.MissingEvidence = false;
        data.AfterEvidence = () => throw new InvalidOperationException("synthetic-private-evidence-error");
        var error = await queries.ReadAsync(data.Request());
        Assert.Equal(InventoryReadOutcome.Unavailable, error.Outcome);
        Assert.DoesNotContain("synthetic-private", JsonSerializer.Serialize(error), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("clock")]
    [InlineData("planner")]
    [InlineData("integrity")]
    [InlineData("projection")]
    [InlineData("commit")]
    public async Task CancellationAfterSuccessfulDependenciesAlwaysPropagates(string boundary)
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        using var source = new CancellationTokenSource();
        if (boundary == "planner") data.AfterEvidence = source.Cancel;
        IInterceptor interceptor = boundary == "commit" ? new CancelAtCommit(source) : new CancelAtRead(boundary, source);
        await using var context = data.Context(interceptor);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PostgresScopedInventoryQueries(context, data.Engine()).ReadAsync(data.Request(), source.Token));
        Assert.True(source.IsCancellationRequested);
        Assert.Null(context.Database.CurrentTransaction);
    }

    [Fact]
    public async Task RuntimeAclAndOuterTransactionStayClosedAndDatabaseErrorsDoNotLeak()
    {
        await using var data = await ScopedInventoryTestData.CreateAsync(database.ConnectionString);
        await using var runtime = new MegaMaintenance.Infrastructure.Persistence.MaintenanceContext(
            new DbContextOptionsBuilder<MegaMaintenance.Infrastructure.Persistence.MaintenanceContext>()
                .UseNpgsql(HistoryTestEnvironment.ApiRuntimeConnection(data.Store.ConnectionString)).Options);
        Assert.Equal(InventoryReadOutcome.Unavailable,
            (await new PostgresScopedInventoryQueries(runtime, data.Engine()).ReadAsync(data.Request())).Outcome);
        await using var context = data.Context();
        await using var outer = await context.Database.BeginTransactionAsync();
        Assert.Equal(InventoryReadOutcome.Unavailable,
            (await new PostgresScopedInventoryQueries(context, data.Engine()).ReadAsync(data.Request())).Outcome);
        Assert.Same(outer, context.Database.CurrentTransaction);
        await outer.RollbackAsync();
        await using var broken = data.Context(new QueryFault());
        var failure = await new PostgresScopedInventoryQueries(broken, data.Engine()).ReadAsync(data.Request());
        Assert.Equal(InventoryReadOutcome.Unavailable, failure.Outcome);
        Assert.Empty(failure.Items);
        Assert.DoesNotContain("synthetic-private", JsonSerializer.Serialize(failure), StringComparison.Ordinal);
    }

    private sealed class CancelAtRead(string boundary, CancellationTokenSource source) : DbCommandInterceptor
    {
        public override InterceptionResult DataReaderDisposing(DbCommand command, DataReaderDisposingEventData eventData, InterceptionResult result)
        {
            var sql = command.CommandText;
            if ((boundary == "clock" && sql.Contains("clock_timestamp", StringComparison.Ordinal))
                || (boundary == "integrity" && sql.Contains("\"IsValid\" IS NOT TRUE", StringComparison.Ordinal))
                || (boundary == "projection" && sql.Contains("C1-B.3 projection", StringComparison.Ordinal))) source.Cancel();
            return result;
        }
    }
    private sealed class CancelAtCommit(CancellationTokenSource source) : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            source.Cancel();
            return Task.CompletedTask;
        }
    }
    private sealed class QueryFault : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("C1-B.3 rows", StringComparison.Ordinal)) throw new InvalidOperationException("synthetic-private-query-error");
            return ValueTask.FromResult(result);
        }
    }

    // Only a read dependency is hidden. No table, constraint, trigger, role or stored record changes.
    private sealed class HiddenHistoryCut(long treeVersion) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("C1-B.3 rows", StringComparison.Ordinal))
            {
                command.CommandText = command.CommandText.Replace("maintenance.\"LocationChangeSets\"",
                    "(SELECT * FROM maintenance.\"LocationChangeSets\" WHERE \"TreeVersion\"<>@hidden_tree)", StringComparison.Ordinal);
                command.Parameters.Add(new Npgsql.NpgsqlParameter("hidden_tree", treeVersion));
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class QueryTrace : DbCommandInterceptor
    {
        internal int InventoryCommands { get; private set; }
        internal string[] ProjectionColumns { get; private set; } = [];
        internal Exception? Failure { get; private set; }
        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData eventData, CancellationToken cancellationToken = default)
        {
            Failure = eventData.Exception;
            return Task.CompletedTask;
        }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("C1-B.3 rows", StringComparison.Ordinal)) InventoryCommands++;
            return ValueTask.FromResult(result);
        }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("C1-B.3 projection", StringComparison.Ordinal))
                ProjectionColumns = Enumerable.Range(0, result.FieldCount).Select(result.GetName).ToArray();
            return ValueTask.FromResult(result);
        }
    }
}
