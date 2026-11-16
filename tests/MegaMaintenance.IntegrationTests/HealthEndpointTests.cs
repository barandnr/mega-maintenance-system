using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

public sealed class HealthEndpointTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("Host=127.0.0.1;Port=1;Database=synthetic;Username=synthetic;Pooling=false")]
    public async Task Liveness_WithoutADatabase_ReturnsOnlyHealthyStatus(string? connectionString)
    {
        await using var factory = new HealthApiFactory(connectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health", CancellationToken.None);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await AssertStatusBodyAsync(response, "healthy");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("Host=localhost;Database=synthetic")]
    [InlineData("Host=127.0.0.1;Port=1;Database=synthetic;Username=synthetic;Pooling=false")]
    public async Task Readiness_WithMissingInvalidOrUnavailableDatabase_ReturnsSafe503(string? connectionString)
    {
        await using var factory = new HealthApiFactory(connectionString);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health/ready", CancellationToken.None);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await AssertStatusBodyAsync(response, "unhealthy");
    }

    [Fact]
    public async Task Application_ExposesOnlyApprovedRoutesAndDeniesUnknownBusinessRoutes()
    {
        await using var factory = new HealthApiFactory();
        using var client = factory.CreateClient();
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Select(endpoint => endpoint.RoutePattern.RawText!).Order().ToArray();

        Assert.Equal(["/api/auth/antiforgery", "/api/auth/login", "/api/auth/logout", "/api/auth/logout-all", "/api/auth/session", "/api/health", "/api/health/ready"], routes);
        using var response = await client.GetAsync("/api/customers", CancellationToken.None);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    internal static async Task AssertStatusBodyAsync(HttpResponseMessage response, string expectedStatus)
    {
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken.None));
        var property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("status", property.Name);
        Assert.Equal(expectedStatus, property.Value.GetString());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }
}
