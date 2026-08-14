using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

public sealed class HomologationPolicyTests
{
    [Fact]
    public void StagingFailsClosedWhenHttpsProxyOrSecretsAreMissing()
    {
        var errors = HomologationPolicy.Validate(Configuration(), HomologationPolicy.EnvironmentName);

        Assert.Contains(errors, error => error.Contains("TrustForwardedHeaders"));
        Assert.Contains(errors, error => error.Contains("RequireHttps"));
        Assert.Contains(errors, error => error.Contains("Database:Password"));
        Assert.Contains(errors, error => error.Contains("AllowedOrigin"));
    }

    [Fact]
    public void SafeStagingConfigurationIsAccepted()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Proxy:TrustForwardedHeaders"] = "true",
            ["AdminAuth:RequireHttps"] = "true",
            ["AdminAuth:AllowedOrigin"] = "https://admin.homolog.example.com",
            ["Preview:PublicBaseUrl"] = "https://preview.homolog.example.com",
            ["Database:Password"] = new string('d', 32),
            ["AdminAuth:Password"] = new string('a', 32),
            ["Automation:ApiKey"] = new string('k', 32),
            ["CnpjImport:ApiKey"] = new string('c', 32),
            ["Suppression:HashKey"] = new string('s', 32)
        });

        Assert.Empty(HomologationPolicy.Validate(configuration, HomologationPolicy.EnvironmentName));
    }

    [Fact]
    public void StagingRejectsCredentialReuse()
    {
        var repeated = new string('x', 32);
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Proxy:TrustForwardedHeaders"] = "true",
            ["AdminAuth:RequireHttps"] = "true",
            ["AdminAuth:AllowedOrigin"] = "https://admin.homolog.example.com",
            ["Preview:PublicBaseUrl"] = "https://preview.homolog.example.com",
            ["Database:Password"] = new string('d', 32),
            ["AdminAuth:Password"] = new string('a', 32),
            ["Automation:ApiKey"] = repeated,
            ["CnpjImport:ApiKey"] = repeated,
            ["Suppression:HashKey"] = new string('s', 32)
        });

        Assert.Contains(
            HomologationPolicy.Validate(configuration, HomologationPolicy.EnvironmentName),
            error => error.Contains("must be distinct"));
    }

    [Fact]
    public void KeyPerFileDatabaseSettingsBuildConnectionWithoutEnvironmentSecret()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Database:Host"] = "postgres",
            ["Database:Port"] = "5432",
            ["Database:Name"] = "vitrineflow",
            ["Database:Username"] = "vitrineflow_app",
            ["Database:Password"] = "database-secret-from-file"
        });

        var parsed = new NpgsqlConnectionStringBuilder(
            DatabaseConnection.GetConnectionString(configuration));

        Assert.Equal("postgres", parsed.Host);
        Assert.Equal("vitrineflow_app", parsed.Username);
        Assert.Equal("database-secret-from-file", parsed.Password);
    }

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?>? values = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? new Dictionary<string, string?>())
            .Build();
}
