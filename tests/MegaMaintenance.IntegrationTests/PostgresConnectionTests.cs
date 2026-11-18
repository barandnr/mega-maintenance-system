using System.Net;
using Npgsql;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class PostgresConnectionTests
{
    [PostgresFact]
    [Trait("Category", "PostgreSQL")]
    public async Task Readiness_WithRealPostgres18_ReturnsHealthyAfterReadOnlyProbe()
    {
        var connectionString = Environment.GetEnvironmentVariable("MEGA_TEST_POSTGRES_CONNECTION");
        Assert.False(string.IsNullOrWhiteSpace(connectionString));
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.True(settings.Database?.EndsWith("_tests", StringComparison.Ordinal) == true,
            "A dedicated database with the _tests suffix is required.");
        Assert.False(string.Equals(Environment.GetEnvironmentVariable("ConnectionStrings__PostgreSql"),
            connectionString, StringComparison.Ordinal), "Test and application connections must be separate.");

        await using (var connection = new NpgsqlConnection(connectionString))
        {
            await connection.OpenAsync(CancellationToken.None);
            Assert.Equal(18, connection.PostgreSqlVersion.Major);
            await using var command = new NpgsqlCommand("SELECT 1", connection);
            Assert.Equal(1, await command.ExecuteScalarAsync(CancellationToken.None));
        }

        await using var factory = new HealthApiFactory(HistoryTestEnvironment.ApiRuntimeConnection(connectionString!));
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/api/health/ready", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await HealthEndpointTests.AssertStatusBodyAsync(response, "healthy");
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEGA_TEST_POSTGRES_CONNECTION"))
            && Environment.GetEnvironmentVariable("CI") != "true")
        {
            Skip = "MEGA_TEST_POSTGRES_CONNECTION is missing. A dedicated PostgreSQL 18 test database is required.";
        }
    }
}
