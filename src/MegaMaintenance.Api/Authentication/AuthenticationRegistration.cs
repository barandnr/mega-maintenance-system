using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;

namespace MegaMaintenance.Api.Authentication;

internal static class AuthenticationRegistration
{
    internal static void AddSecureSessions(this WebApplicationBuilder builder)
    {
        ConfigureKeys(builder);
        builder.Services.AddScoped<SessionCookieEvents>();
        builder.Services.AddAuthentication(SessionCookieEvents.Scheme).AddCookie(SessionCookieEvents.Scheme, options =>
        {
            options.Cookie.Name = "__Host-MegaSession";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.EventsType = typeof(SessionCookieEvents);
        });
        builder.Services.AddAuthorization(options =>
        {
            // Authentication alone grants no future business/terminal access. Explicit session-only policy for A2.
            options.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser()
                .RequireAssertion(_ => false).Build();
            options.FallbackPolicy = options.DefaultPolicy;
            options.AddPolicy("SessionOnly", policy => policy.RequireAuthenticatedUser());
        });
        builder.Services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "__Host-MegaAntiforgery";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.Path = "/";
        });
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
                { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == "login"
                    ? RateLimitPartition.GetConcurrencyLimiter("password-hashing", _ =>
                        new ConcurrencyLimiterOptions { PermitLimit = 4, QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter("other"));
        });
        // Framework diagnostics may contain cookie claims/DB parameter details. Keep the auth boundary silent.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Antiforgery", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware", LogLevel.None);
        builder.Logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
        builder.Logging.AddFilter("Npgsql", LogLevel.None);
    }

    private static void ConfigureKeys(WebApplicationBuilder builder)
    {
        var protection = builder.Services.AddDataProtection()
            .SetApplicationName("MegaMaintenance:" + builder.Environment.EnvironmentName);
        if (builder.Environment.IsDevelopment()) return; // Framework's persistent per-user development key ring.
        if (builder.Environment.IsEnvironment("Testing"))
        {
            // Explicit in-memory test host only. Real HTTPS tests use Development and persistent keys.
            protection.UseEphemeralDataProtectionProvider();
            return;
        }
        builder.Services.AddSingleton<IDataProtectionProvider>(services =>
        {
            var configuration = services.GetRequiredService<IConfiguration>();
            var directory = configuration["Authentication:KeyRingPath"];
            var certificatePath = configuration["Authentication:KeyEncryptionCertificatePath"];
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)
                || string.IsNullOrWhiteSpace(certificatePath) || !Path.IsPathFullyQualified(certificatePath)
                || !configuration.GetValue<bool>("Authentication:KeyRingAccessRestricted"))
                throw new InvalidOperationException("A restricted persistent key ring and encryption certificate must be configured.");
            var certificate = X509CertificateLoader.LoadPkcs12FromFile(certificatePath,
                configuration["Authentication:KeyEncryptionCertificatePassword"]);
            if (!certificate.HasPrivateKey || certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow
                || certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
                throw new InvalidOperationException("A valid key encryption certificate with a private key is required.");
            return DataProtectionProvider.Create(new DirectoryInfo(directory), options => options
                .SetApplicationName("MegaMaintenance:" + services.GetRequiredService<IHostEnvironment>().EnvironmentName)
                .ProtectKeysWithCertificate(certificate));
        });
    }
}
