using System.Diagnostics;
using System.Net;
using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

[Collection("Identity database")]
public sealed class HttpsBrowserTests(IdentityDatabaseFixture database)
{
    [Fact]
    public async Task TrustedKestrelHttpsAndDesktopAndMobileChromiumExerciseRealAuthentication()
    {
        await using var factory = new AuthApiFactory(database.ConnectionString, environment: "Development");
        factory.UseKestrel(options => options.Listen(IPAddress.Loopback, 0, listen => listen.UseHttps()));
        factory.StartServer();
        var addresses = factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        var address = Assert.Single(addresses).Replace("127.0.0.1", "localhost", StringComparison.Ordinal);
        Assert.StartsWith("https://", address, StringComparison.Ordinal);
        // Default .NET certificate validation must succeed too.
        using var client = new HttpClient();
        using var health = await client.GetAsync(address + "/api/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var user = await SessionTestAccounts.CreateAsync(factory.Services);
        var repositoryRoot = Path.GetFullPath(typeof(HttpsBrowserTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!);
        var evidenceDirectory = Path.Combine(repositoryRoot, "artifacts", "auth-browser-results", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(evidenceDirectory);
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = Path.Combine(repositoryRoot, "frontend"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        start.ArgumentList.Add("node_modules/@playwright/test/cli.js");
        start.ArgumentList.Add("test");
        start.ArgumentList.Add("--config=playwright.auth.config.ts");
        start.Environment["MEGA_AUTH_TEST_EVIDENCE_DIRECTORY"] = evidenceDirectory;
        start.Environment["MEGA_AUTH_TEST_URL"] = address;
        start.Environment["MEGA_AUTH_TEST_USER"] = user.UserName;
        start.Environment["MEGA_AUTH_TEST_PASSWORD"] = SessionTestAccounts.Password;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        var evidence = await output + await error;
        await File.WriteAllTextAsync(Path.Combine(evidenceDirectory, "browser-output.txt"), evidence);
        Assert.True(process.ExitCode == 0, evidence);
        Assert.Contains("2 passed", evidence, StringComparison.Ordinal);
    }
}
