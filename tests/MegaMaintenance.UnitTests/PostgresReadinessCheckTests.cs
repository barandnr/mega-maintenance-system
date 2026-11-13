using MegaMaintenance.Infrastructure.Health;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MegaMaintenance.UnitTests;

public sealed class PostgresReadinessCheckTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingConfiguration_ReturnsUnhealthyWithoutAnException(string? connectionString)
    {
        var check = new PostgresReadinessCheck(connectionString);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Database configuration is missing.", result.Description);
        Assert.Null(result.Exception);
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("UnknownOption=synthetic")]
    [InlineData("Host=localhost;Port=-1")]
    public async Task MalformedConfiguration_ReturnsSafeFailure(string connectionString)
    {
        var check = new PostgresReadinessCheck(connectionString);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Database configuration is invalid.", result.Description);
        Assert.Null(result.Exception);
        Assert.Empty(result.Data);
    }

    [Theory]
    [InlineData("Database=synthetic;Username=synthetic")]
    [InlineData("Host=localhost;Username=synthetic")]
    [InlineData("Host=localhost;Database=synthetic")]
    public async Task IncompleteConfiguration_ReturnsUnhealthyBeforeConnecting(string connectionString)
    {
        var check = new PostgresReadinessCheck(connectionString);

        var result = await check.CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Unhealthy, result.Status);
        Assert.Equal("Database configuration is incomplete.", result.Description);
        Assert.Null(result.Exception);
    }

    [Fact]
    public async Task CancelledProbe_PropagatesCallerCancellation()
    {
        var check = new PostgresReadinessCheck(
            "Host=127.0.0.1;Port=1;Database=synthetic;Username=synthetic;Pooling=false");
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            check.CheckHealthAsync(new HealthCheckContext(), cancellation.Token));
    }
}
