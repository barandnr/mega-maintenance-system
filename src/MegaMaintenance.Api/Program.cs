using MegaMaintenance.Infrastructure.Health;
using MegaMaintenance.Infrastructure.Identity;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddIdentityStorage(builder.Configuration.GetConnectionString("PostgreSql"));

builder.Services.AddSingleton(services => new PostgresReadinessCheck(
    services.GetRequiredService<IConfiguration>().GetConnectionString("PostgreSql")));
builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessCheck>("postgresql", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

app.UseExceptionHandler(error => error.Run(context =>
    Results.Problem(statusCode: StatusCodes.Status500InternalServerError,
        title: "An unexpected error occurred.").ExecuteAsync(context)));

app.MapHealthChecks("/api/health", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteHealthResponseAsync
});

app.MapHealthChecks("/api/health/ready", new HealthCheckOptions
{
    ResponseWriter = WriteHealthResponseAsync
});

app.Run();

static Task WriteHealthResponseAsync(HttpContext context, HealthReport report) =>
    context.Response.WriteAsJsonAsync(
        new { status = report.Status == HealthStatus.Healthy ? "healthy" : "unhealthy" },
        context.RequestAborted);

public partial class Program;
