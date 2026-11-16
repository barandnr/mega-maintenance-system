using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

public sealed class ExceptionResponseTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public async Task UnhandledFailure_ReturnsGenericProblemWithoutExceptionDetails(string environment)
    {
        await using var factory = new HealthApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, FailureStartupFilter>());
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/synthetic-failure", CancellationToken.None);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(CancellationToken.None));
        Assert.Equal("An unexpected error occurred.", body.RootElement.GetProperty("title").GetString());
        Assert.False(body.RootElement.TryGetProperty("detail", out _));
        Assert.False(body.RootElement.TryGetProperty("exception", out _));
        Assert.DoesNotContain("synthetic-failure", body.RootElement.ToString(), StringComparison.Ordinal);
    }

    private sealed class FailureStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints => endpoints.MapGet("/synthetic-failure",
                (Func<IResult>)(() => throw new InvalidOperationException("synthetic-failure"))).AllowAnonymous());
        };
    }
}
