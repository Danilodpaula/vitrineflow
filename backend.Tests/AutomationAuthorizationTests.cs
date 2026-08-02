using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class AutomationAuthorizationTests
{
    [Fact]
    public void MatchingHeader_IsAuthorized()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[AutomationAuthorization.HeaderName] = "test-secret";

        Assert.True(AutomationAuthorization.IsAuthorized(
            context.Request,
            BuildConfiguration("test-secret")));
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
            BuildConfiguration("test-secret")));
    }

    private static IConfiguration BuildConfiguration(string secret) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Automation:ApiKey"] = secret
            })
            .Build();
}
