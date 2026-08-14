using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;
using Xunit;

public sealed class AdminAuthenticationPolicyTests
{
    [Fact]
    public void PlaceholderPasswordFailsClosed()
    {
        var configuration = Configuration(password: "replace-with-a-long-random-admin-password");

        Assert.False(AdminCredentialPolicy.IsConfigured(configuration));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short-password")]
    public void MissingOrShortPasswordFailsClosed(string? password)
    {
        Assert.False(AdminCredentialPolicy.IsConfigured(Configuration(password)));
    }

    [Fact]
    public void StrongConfiguredCredentialCanBeVerified()
    {
        var configuration = Configuration("a-strong-local-password-2026");

        Assert.True(AdminCredentialPolicy.IsConfigured(configuration));
        Assert.True(AdminCredentialPolicy.Verify(
            configuration,
            "DANILO",
            "a-strong-local-password-2026"));
    }

    [Fact]
    public void WrongPasswordIsRejected()
    {
        var configuration = Configuration("a-strong-local-password-2026");

        Assert.False(AdminCredentialPolicy.Verify(
            configuration,
            "danilo",
            "another-strong-password-2026"));
    }

    [Fact]
    public void PasswordRotationInvalidatesExistingPrincipal()
    {
        var original = Configuration("a-strong-local-password-2026");
        var rotated = Configuration("a-different-local-password-2026");
        var principal = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim(
                AdminCredentialPolicy.CredentialVersionClaimType,
                AdminCredentialPolicy.GetCredentialVersion(original)!)
        }, "test"));

        Assert.True(AdminCredentialPolicy.IsPrincipalCurrent(principal, original));
        Assert.False(AdminCredentialPolicy.IsPrincipalCurrent(principal, rotated));
    }

    [Theory]
    [InlineData("GET", false)]
    [InlineData("HEAD", false)]
    [InlineData("OPTIONS", false)]
    [InlineData("TRACE", false)]
    [InlineData("POST", true)]
    [InlineData("PUT", true)]
    [InlineData("PATCH", true)]
    [InlineData("DELETE", true)]
    public void AntiforgeryPolicyProtectsUnsafeMethods(string method, bool expected)
    {
        Assert.Equal(expected, AdminAntiforgeryPolicy.RequiresValidation(method, explicitlySkipped: false));
    }

    [Fact]
    public void ExplicitAutomationSkipBypassesAntiforgery()
    {
        Assert.False(AdminAntiforgeryPolicy.RequiresValidation("POST", explicitlySkipped: true));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(8, 8)]
    [InlineData(72, 24)]
    public void SessionDurationIsBounded(int configuredHours, int expectedHours)
    {
        var configuration = Configuration(
            "a-strong-local-password-2026",
            new Dictionary<string, string?> { ["AdminAuth:SessionHours"] = configuredHours.ToString() });

        Assert.Equal(expectedHours, AdminCredentialPolicy.GetSessionHours(configuration));
    }

    [Fact]
    public void AllowedOriginDropsPathsAndQueries()
    {
        var configuration = Configuration(
            "a-strong-local-password-2026",
            new Dictionary<string, string?>
            {
                ["AdminAuth:AllowedOrigin"] = "https://admin.example.com/path?query=ignored"
            });

        Assert.Equal("https://admin.example.com", AdminCredentialPolicy.GetAllowedOrigin(configuration));
    }

    [Fact]
    public void AuditActorComesFromTheCurrentConfiguredAuthenticatedAdmin()
    {
        var configuration = Configuration("a-strong-local-password-2026");
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "danilo")],
                "test"))
        };

        Assert.Equal("danilo", AuthenticatedActorPolicy.Resolve(context, configuration));
    }

    [Fact]
    public void AuditActorRejectsAnIdentityThatDoesNotMatchConfiguration()
    {
        var configuration = Configuration("a-strong-local-password-2026");
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "another-admin")],
                "test"))
        };

        Assert.Throws<UnauthorizedAccessException>(() =>
            AuthenticatedActorPolicy.Resolve(context, configuration));
    }

    private static IConfiguration Configuration(
        string? password,
        IReadOnlyDictionary<string, string?>? additional = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["AdminAuth:Username"] = "danilo",
            ["AdminAuth:Password"] = password
        };
        if (additional is not null)
        {
            foreach (var item in additional)
            {
                values[item.Key] = item.Value;
            }
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
    }
}
