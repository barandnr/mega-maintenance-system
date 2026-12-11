using MegaMaintenance.Api.Authentication;
using MegaMaintenance.Api.Authorization;
using MegaMaintenance.Api.Terminals;
using MegaMaintenance.Application.Records;
using MegaMaintenance.Infrastructure.Health;
using MegaMaintenance.Infrastructure.Identity;
using MegaMaintenance.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddIdentityStorage(services => services.GetRequiredService<IConfiguration>().GetConnectionString("PostgreSql"));
builder.Services.AddMaintenanceStorage(services => services.GetRequiredService<IConfiguration>().GetConnectionString("PostgreSql"));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IRecordActorContext, SessionRecordActorContext>();
builder.AddSecureSessions();
builder.Services.AddBusinessAccessAuthorization();

builder.Services.AddSingleton(services => new PostgresReadinessCheck(
    services.GetRequiredService<IConfiguration>().GetConnectionString("PostgreSql")));
builder.Services.AddHealthChecks()
    .AddCheck<PostgresReadinessCheck>("postgresql", timeout: TimeSpan.FromSeconds(5));

var app = builder.Build();

// Fail during startup, including unreadable/unwritable key storage, rather than silently using temporary production keys.
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
    app.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("StartupKeyCheck").Protect("key-check");

app.UseExceptionHandler(error => error.Run(context =>
    Results.Problem(statusCode: StatusCodes.Status500InternalServerError,
        title: "An unexpected error occurred.").ExecuteAsync(context)));

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api/auth"))
        context.Response.Headers.CacheControl = "no-store";
    await next(context);
});
app.UseRouting();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.MapAuthenticationEndpoints();
app.MapPilotTerminalList();

app.MapHealthChecks("/api/health", new HealthCheckOptions
{
    Predicate = _ => false,
    ResponseWriter = WriteHealthResponseAsync
}).AllowAnonymous();

app.MapHealthChecks("/api/health/ready", new HealthCheckOptions
{
    ResponseWriter = WriteHealthResponseAsync
}).AllowAnonymous();

app.Run();

static Task WriteHealthResponseAsync(HttpContext context, HealthReport report) =>
    context.Response.WriteAsJsonAsync(
        new { status = report.Status == HealthStatus.Healthy ? "healthy" : "unhealthy" },
        context.RequestAborted);

public partial class Program;
