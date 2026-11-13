using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace MegaMaintenance.UnitTests;

public sealed class ArchitectureTests
{
    private static readonly string RepositoryRoot = Path.GetFullPath(
        typeof(ArchitectureTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryRoot").Value!);

    [Theory]
    [InlineData("Domain", "")]
    [InlineData("Application", "Domain")]
    [InlineData("Infrastructure", "Application,Domain")]
    [InlineData("Api", "Application,Infrastructure")]
    public async Task EvaluatedProjects_RespectLayerDependencies(string layer, string expectedLayers)
    {
        var projectPath = Path.Combine(RepositoryRoot, "src", $"MegaMaintenance.{layer}",
            $"MegaMaintenance.{layer}.csproj");
        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("msbuild");
        startInfo.ArgumentList.Add(projectPath);
        startInfo.ArgumentList.Add("-getItem:ProjectReference,PackageReference,FrameworkReference");
        using var process = Process.Start(startInfo)!;
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        var output = await outputTask;
        var errors = await errorTask;
        Assert.True(process.ExitCode == 0, errors);

        using var evaluation = JsonDocument.Parse(output);
        var items = evaluation.RootElement.GetProperty("Items");
        var actualReferences = items.GetProperty("ProjectReference").EnumerateArray()
            .Select(item => Path.GetFullPath(item.GetProperty("FullPath").GetString()!))
            .Order(StringComparer.Ordinal).ToArray();
        var expectedReferences = expectedLayers.Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Path.Combine(RepositoryRoot, "src", $"MegaMaintenance.{name}",
                $"MegaMaintenance.{name}.csproj"))
            .Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedReferences, actualReferences);

        if (layer is "Domain" or "Application")
        {
            var frameworkReferences = items.GetProperty("FrameworkReference").EnumerateArray()
                .Select(item => item.GetProperty("Identity").GetString()!);
            Assert.All(frameworkReferences, name => Assert.Equal("Microsoft.NETCore.App", name));

            // Resolved assets include transitive packages and imports from shared MSBuild files.
            var assetsPath = Path.Combine(Path.GetDirectoryName(projectPath)!, "obj", "project.assets.json");
            using var assets = JsonDocument.Parse(await File.ReadAllTextAsync(assetsPath, timeout.Token));
            var libraries = assets.RootElement.GetProperty("libraries").EnumerateObject();
            Assert.DoesNotContain(libraries, library =>
                library.Name.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase)
                || library.Name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase)
                || library.Name.StartsWith("Npgsql", StringComparison.OrdinalIgnoreCase));
        }
    }
}
