using System.Net;
using Xunit;

public sealed class WebsitePresencePolicyTests
{
    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData(" https://example.com/path#section ", "https://example.com/path")]
    [InlineData("http://example.com", "http://example.com/")]
    public void TryNormalizeWebsiteUrl_AcceptsAndCanonicalizesHttpAddresses(
        string value,
        string expected)
    {
        var valid = WebsitePresencePolicy.TryNormalizeWebsiteUrl(
            value,
            out var uri,
            out var errorCode,
            out var errorMessage);

        Assert.True(valid);
        Assert.Equal(expected, uri!.ToString());
        Assert.Null(errorCode);
        Assert.Null(errorMessage);
    }

    [Theory]
    [InlineData(null, "website_not_provided")]
    [InlineData(" ", "website_not_provided")]
    [InlineData("ftp://example.com", "invalid_url")]
    [InlineData("https://user:secret@example.com", "credentials_not_allowed")]
    public void TryNormalizeWebsiteUrl_RejectsUnsafeOrUnsupportedValues(
        string? value,
        string expectedErrorCode)
    {
        var valid = WebsitePresencePolicy.TryNormalizeWebsiteUrl(
            value,
            out var uri,
            out var errorCode,
            out var errorMessage);

        Assert.False(valid);
        Assert.Null(uri);
        Assert.Equal(expectedErrorCode, errorCode);
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("192.0.2.1")]
    [InlineData("198.51.100.1")]
    [InlineData("203.0.113.1")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2001:db8::1")]
    public void IsPublicAddress_BlocksPrivateLocalAndReservedNetworks(string value)
    {
        Assert.False(WebsitePresencePolicy.IsPublicAddress(IPAddress.Parse(value)));
    }

    [Theory]
    [InlineData("1.1.1.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void IsPublicAddress_AllowsPublicNetworks(string value)
    {
        Assert.True(WebsitePresencePolicy.IsPublicAddress(IPAddress.Parse(value)));
    }

    [Theory]
    [InlineData(200, "verified")]
    [InlineData(301, "verified")]
    [InlineData(401, "verified")]
    [InlineData(404, "failed")]
    [InlineData(503, "unavailable")]
    public void StatusForHttpCode_ProducesUnderstandableState(int statusCode, string expected)
    {
        Assert.Equal(expected, WebsitePresencePolicy.StatusForHttpCode(statusCode));
    }
}

public sealed class WebsiteQualityPolicyTests
{
    [Fact]
    public void Assess_ReturnsGoodScoreForCompleteResponsiveDocument()
    {
        const string html = """
            <!doctype html>
            <html lang="pt-BR">
              <head>
                <title>Empresa de exemplo</title>
                <meta name="viewport" content="width=device-width, initial-scale=1">
                <meta name="description" content="Serviços locais de exemplo.">
              </head>
              <body><main><h1>Empresa de exemplo</h1></main></body>
            </html>
            """;

        var result = WebsiteQualityPolicy.Assess(
            new Uri("https://example.com/"),
            html,
            durationMs: 900);

        Assert.Equal("good", result.Status);
        Assert.Equal(100, result.Score);
        Assert.Equal("ready", result.MobileStatus);
        Assert.All(result.Checks, check => Assert.Equal("passed", check.Status));
    }

    [Fact]
    public void Assess_ExplainsCriticalScoreWithoutMobileOrSemanticSignals()
    {
        const string html = "<html><body><p>Conteúdo sem estrutura.</p></body></html>";

        var result = WebsiteQualityPolicy.Assess(
            new Uri("http://example.com/"),
            html,
            durationMs: 6000);

        Assert.Equal("critical", result.Status);
        Assert.Equal(10, result.Score);
        Assert.Equal("needs_attention", result.MobileStatus);
        Assert.Contains(
            result.Checks,
            check => check.Id == "responsive_viewport" && check.Status == "failed");
        Assert.Contains(
            result.Checks,
            check => check.Id == "secure_transport" && check.Status == "failed");
    }

    [Theory]
    [InlineData("text/html")]
    [InlineData("TEXT/HTML")]
    [InlineData("application/xhtml+xml")]
    public void IsHtmlMediaType_AcceptsSupportedHtmlTypes(string mediaType)
    {
        Assert.True(WebsiteQualityPolicy.IsHtmlMediaType(mediaType));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("text/plain")]
    public void IsHtmlMediaType_RejectsUnsupportedTypes(string? mediaType)
    {
        Assert.False(WebsiteQualityPolicy.IsHtmlMediaType(mediaType));
    }
}
