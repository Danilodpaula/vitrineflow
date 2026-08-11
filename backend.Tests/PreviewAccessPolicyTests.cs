using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class PreviewAccessPolicyTests
{
    private static readonly DateTime Now = new(2026, 8, 8, 14, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("ready", true)]
    [InlineData("approved", true)]
    [InlineData("draft", false)]
    [InlineData("rejected", false)]
    [InlineData("expired", false)]
    [InlineData("superseded", false)]
    public void OnlyReadyAndApprovedPreviewsAreAccessible(string status, bool expected)
    {
        Assert.Equal(expected, PreviewAccessPolicy.IsAccessible(status, Now.AddHours(1), Now));
    }

    [Theory]
    [InlineData("draft", true)]
    [InlineData("ready", true)]
    [InlineData("approved", true)]
    [InlineData("rejected", false)]
    [InlineData("superseded", false)]
    public void OnlyNonTerminalStoredStatusesAreSupersedable(string status, bool expected)
    {
        Assert.Equal(expected, PreviewAccessPolicy.IsSupersedable(status));
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("superseded")]
    public void TerminalStatusIsPreservedAfterExpiration(string status)
    {
        Assert.Equal(status, PreviewAccessPolicy.GetDisplayStatus(status, Now.AddMinutes(-1), Now));
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("approved")]
    [InlineData("draft")]
    public void AccessiblePreviewBecomesExpiredAtItsDeadline(string status)
    {
        if (status is "ready" or "approved")
        {
            Assert.False(PreviewAccessPolicy.IsAccessible(status, Now, Now));
        }
        Assert.Equal("expired", PreviewAccessPolicy.GetDisplayStatus(status, Now, Now));
    }

    [Theory]
    [InlineData("0123456789abcdef0123456789abcdef", true)]
    [InlineData("0123456789abcdef0123456789abcde-", true)]
    [InlineData("short", false)]
    [InlineData("0123456789abcdef0123456789abcde+", false)]
    [InlineData("0123456789abcdef0123456789abcde/", false)]
    [InlineData("0123456789abcdef0123456789abcdefx", false)]
    public void TokenFormatAcceptsOnlyUrlSafe32CharacterTokens(string token, bool expected)
    {
        Assert.Equal(expected, PreviewAccessPolicy.IsTokenFormatValid(token));
    }

    [Fact]
    public void TokenFormatRejectsNull()
    {
        Assert.False(PreviewAccessPolicy.IsTokenFormatValid(null));
    }

    [Theory]
    [InlineData("approved", "Aprovado após revisão visual.", true)]
    [InlineData("rejected", "Acesso revogado por solicitação.", true)]
    [InlineData("ready", "Motivo válido.", false)]
    [InlineData("approved", "", false)]
    [InlineData("rejected", "x", false)]
    public void PreviewReviewRequiresSupportedDecisionAndReason(
        string decision,
        string reason,
        bool valid)
    {
        var errors = PreviewAccessPolicy.ValidateReview(new ReviewPreviewRequest(decision, reason));

        Assert.Equal(valid, errors.Count == 0);
    }

    [Fact]
    public void PublicPreviewPayloadContainsOnlyDisplayContent()
    {
        var payload = new PreviewContentResponse(
            "Empresa fictícia",
            "Climatização",
            "Manaus",
            "AM",
            "climatizacao-v1",
            "Demonstração não oficial.",
            "Título",
            "Introdução",
            new[] { "Serviço provisório" },
            Now.AddDays(7));

        var json = JsonSerializer.Serialize(
            payload,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("businessId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("leadScoreId", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("phone", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"id\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InvalidPublicTokenReturnsNotFoundWithPrivacyHeadersWithoutOpeningDatabase()
    {
        var configuration = new ConfigurationBuilder().Build();
        var context = new DefaultHttpContext();

        var result = await PreviewRepository.GetByTokenAsync(
            configuration,
            context.Response,
            "invalid",
            CancellationToken.None);

        var statusResult = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        var error = Assert.IsType<ApiError>(valueResult.Value);

        Assert.Equal(StatusCodes.Status404NotFound, statusResult.StatusCode);
        Assert.Equal("preview_not_found", error.Code);
        Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
        Assert.Equal(
            "noindex, nofollow, noarchive",
            context.Response.Headers["X-Robots-Tag"].ToString());
    }
}
