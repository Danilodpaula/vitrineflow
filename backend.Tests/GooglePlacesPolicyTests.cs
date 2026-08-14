using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class GooglePlacesPolicyTests
{
    [Fact]
    public void ProviderFailsClosedUntilEverySettingIsPresent()
    {
        var disabled = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:Enabled"] = "true",
            ["GooglePlaces:Enabled"] = "false",
            ["GooglePlaces:ApiKey"] = "server-side-test-key-123"
        });
        var enabled = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:Enabled"] = "true",
            ["GooglePlaces:Enabled"] = "true",
            ["GooglePlaces:ApiKey"] = "server-side-test-key-123"
        });

        Assert.False(GooglePlacesPolicy.IsReady(disabled));
        Assert.True(GooglePlacesPolicy.IsReady(enabled));
    }

    [Fact]
    public void CandidateParsingKeepsResultsTransientAndRanksIdentity()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "places": [
                {
                  "id": "place-low",
                  "displayName": { "text": "Outra Oficina" },
                  "formattedAddress": "Manaus, AM",
                  "googleMapsUri": "https://maps.google.com/?cid=1",
                  "businessStatus": "OPERATIONAL"
                },
                {
                  "id": "place-high",
                  "displayName": { "text": "Clima Norte Refrigeração" },
                  "formattedAddress": "Manaus, AM",
                  "websiteUri": "https://climanorte.example",
                  "googleMapsUri": "https://maps.google.com/?cid=2",
                  "businessStatus": "OPERATIONAL"
                }
              ]
            }
            """);

        var candidates = GooglePlacesPolicy.ParseCandidates(
            document,
            "Clima Norte Refrigeração");

        Assert.Equal("place-high", candidates[0].PlaceId);
        Assert.Equal("high", candidates[0].IdentityConfidence);
        Assert.DoesNotContain(
            candidates,
            candidate => candidate.PlaceId.Contains("review", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Clima Norte", "Clima Norte", 1)]
    [InlineData("Clima Norte", "Clima Norte Refrigeração", 0.667)]
    [InlineData("Clima Norte", "Oficina Sul", 0)]
    public void SimilarityIsDeterministic(
        string expected,
        string candidate,
        double similarity)
    {
        Assert.Equal(similarity, GooglePlacesPolicy.NameSimilarity(expected, candidate), 3);
    }

    private static IConfiguration Configuration(IDictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
