using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class AutomationAuthorizationTests
{
    [Fact]
    public void MatchingHeader_IsAuthorized()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[AutomationAuthorization.HeaderName] = "test-secret-value";

        Assert.True(AutomationAuthorization.IsAuthorized(
            context.Request,
            BuildConfiguration("test-secret-value")));
    }

    [Fact]
    public void CnpjImportRequiresDedicatedKeyAndRejectsGeneralAutomationKey()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[AutomationAuthorization.HeaderName] = "general-secret-value";
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Automation:ApiKey"] = "general-secret-value",
                [AutomationAuthorization.CnpjImportConfigurationKey] = "cnpj-secret-value"
            })
            .Build();

        Assert.False(AutomationAuthorization.IsCnpjImportAuthorized(context.Request, configuration));

        context.Request.Headers[AutomationAuthorization.HeaderName] = "cnpj-secret-value";
        Assert.True(AutomationAuthorization.IsCnpjImportAuthorized(context.Request, configuration));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("replace-with-a-separate-long-random-local-key")]
    [InlineData("replace-with-a-dedicated-long-random-cnpj-import-key")]
    public void PublicOrWeakPlaceholderKeysAreRejected(string value)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[AutomationAuthorization.HeaderName] = value;

        Assert.False(AutomationAuthorization.IsAuthorized(
            context.Request,
            BuildConfiguration(value)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("wrong-secret")]
    public void MissingOrDifferentHeader_IsRejected(string? provided)
    {
        var context = new DefaultHttpContext();
        if (provided is not null)
        {
            context.Request.Headers[AutomationAuthorization.HeaderName] = provided;
        }

        Assert.False(AutomationAuthorization.IsAuthorized(
            context.Request,
            BuildConfiguration("test-secret-value")));
    }

    private static IConfiguration BuildConfiguration(string secret) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Automation:ApiKey"] = secret
            })
            .Build();
}
