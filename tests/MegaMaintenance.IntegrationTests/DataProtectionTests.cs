using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MegaMaintenance.IntegrationTests;

public sealed class DataProtectionTests
{
    [Theory]
    [InlineData("missing")]
    [InlineData("relative")]
    [InlineData("unverified-acl")]
    [InlineData("expired-certificate")]
    [InlineData("public-only")]
    [InlineData("future-certificate")]
    public async Task ProductionRefusesUnsafeOrMissingKeyConfiguration(string condition)
    {
        var configuration = CreateKeyConfiguration(condition);
        await using var factory = new AuthApiFactory("", environment: "Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

    [Fact]
    public async Task EncryptedKeysSurviveRestartAndDifferentEnvironmentsCannotUnprotect()
    {
        var configuration = CreateKeyConfiguration("valid");
        string value;
        await using (var first = new AuthApiFactory("", environment: "Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration))))
        {
            using var client = first.CreateClient();
            value = first.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("synthetic-test").Protect("synthetic-value");
        }
        await using var restarted = new AuthApiFactory("", environment: "Production").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        using var restartedClient = restarted.CreateClient();
        Assert.Equal("synthetic-value", restarted.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("synthetic-test").Unprotect(value));
        var xml = await File.ReadAllTextAsync(Assert.Single(Directory.GetFiles(configuration["Authentication:KeyRingPath"]!, "key-*.xml")));
        Assert.Contains("encryptedSecret", xml, StringComparison.Ordinal);
        Assert.Contains("EncryptedData", xml, StringComparison.Ordinal);
        await using var staging = new AuthApiFactory("", environment: "Staging").WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        using var stagingClient = staging.CreateClient();
        Assert.Throws<CryptographicException>(() => staging.Services.GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("synthetic-test").Unprotect(value));
    }

    internal static Dictionary<string, string?> CreateKeyConfiguration(string condition)
    {
        var directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/a2-test-keys/", Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=synthetic-key-encryption-only", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(condition == "future-certificate" ? 1 : -2),
            DateTimeOffset.UtcNow.AddDays(condition == "expired-certificate" ? -1 : 2));
        var password = Guid.NewGuid().ToString("N");
        var path = Path.Combine(directory, "synthetic.pfx");
        if (condition == "public-only")
        {
            using var publicCertificate = X509CertificateLoader.LoadCertificate(certificate.Export(X509ContentType.Cert));
            File.WriteAllBytes(path, publicCertificate.Export(X509ContentType.Pfx, password));
        }
        else File.WriteAllBytes(path, certificate.Export(X509ContentType.Pfx, password));
        return new Dictionary<string, string?>
        {
            ["Authentication:KeyRingPath"] = condition == "missing" ? null : condition == "relative" ? "relative-path" : directory,
            ["Authentication:KeyRingAccessRestricted"] = (condition != "unverified-acl").ToString(),
            ["Authentication:KeyEncryptionCertificatePath"] = path,
            ["Authentication:KeyEncryptionCertificatePassword"] = password
        };
    }
}
