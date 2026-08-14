using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class TrustedEnrichmentHardeningTests
{
    [Fact]
    public void AutomaticRequestFingerprintIncludesProviderSelectionAndBusinessScope()
    {
        var firstBusiness = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var secondBusiness = Guid.Parse("10000000-0000-0000-0000-000000000002");

        var withGoogle = TrustedEnrichmentPipeline.ComputeAutomaticRequestFingerprint(
            firstBusiness,
            "snapshot-1",
            includeGooglePlaces: true);

        Assert.Equal(64, withGoogle.Length);
        Assert.Equal(
            withGoogle,
            TrustedEnrichmentPipeline.ComputeAutomaticRequestFingerprint(
                firstBusiness,
                "snapshot-1",
                includeGooglePlaces: true));
        Assert.NotEqual(
            withGoogle,
            TrustedEnrichmentPipeline.ComputeAutomaticRequestFingerprint(
                firstBusiness,
                "snapshot-1",
                includeGooglePlaces: false));
        Assert.NotEqual(
            withGoogle,
            TrustedEnrichmentPipeline.ComputeAutomaticRequestFingerprint(
                secondBusiness,
                "snapshot-1",
                includeGooglePlaces: true));
        Assert.NotEqual(
            withGoogle,
            TrustedEnrichmentPipeline.ComputeAutomaticRequestFingerprint(
                firstBusiness,
                "snapshot-2",
                includeGooglePlaces: true));
    }

    [Fact]
    public void ActorComesFromAuthenticatedPrincipalWithConfiguredFallback()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AdminAuth:Username"] = "configured-admin"
            })
            .Build();
        var authenticated = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "authenticated-operator")],
                authenticationType: "test"))
        };
        var anonymous = new DefaultHttpContext();

        Assert.Equal(
            "authenticated-operator",
            TrustedEnrichmentPipeline.ResolveActor(authenticated, configuration));
        Assert.Equal(
            "configured-admin",
            TrustedEnrichmentPipeline.ResolveActor(anonymous, configuration));
    }

    [Fact]
    public void AutomaticSourceClassificationNeverFabricatesAuthorizationOrOfficialWebsiteProof()
    {
        Assert.Equal(
            EnrichmentPolicy.ValidatedFixture,
            TrustedEnrichmentPipeline.ClassifyStoredIdentitySource(
                isFictitious: true,
                sourceType: BusinessImportPolicy.ManualValidated));
        Assert.Null(TrustedEnrichmentPipeline.ClassifyStoredIdentitySource(
            isFictitious: true,
            sourceType: BusinessImportPolicy.FictitiousDataset));
        Assert.Null(TrustedEnrichmentPipeline.ClassifyStoredIdentitySource(
            isFictitious: false,
            sourceType: BusinessImportPolicy.ManualValidated));
        Assert.Equal(
            EnrichmentPolicy.CnpjOpenData,
            TrustedEnrichmentPipeline.ClassifyStoredIdentitySource(
                isFictitious: false,
                sourceType: EnrichmentPolicy.CnpjOpenData));
        Assert.Equal(
            EnrichmentPolicy.ObservedWebsite,
            TrustedEnrichmentPipeline.ClassifyVerifiedWebsiteSource());
        Assert.NotEqual(
            EnrichmentPolicy.OfficialWebsite,
            TrustedEnrichmentPipeline.ClassifyVerifiedWebsiteSource());
    }

    [Fact]
    public void AutomaticGoogleEvidenceUsesCanonicalAttributionAndMatchingPlaceId()
    {
        var observedAt = new DateTime(2026, 8, 13, 12, 0, 0, DateTimeKind.Utc);
        var candidate = new GooglePlaceMatchCandidate(
            "ChIJ-safe-id",
            "Empresa Segura",
            "Manaus, AM",
            null,
            "https://maps.google.com/?cid=1",
            "OPERATIONAL",
            "high",
            0.97);

        var evidence = TrustedEnrichmentPipeline.CreateGoogleMatchEvidence(candidate, observedAt);

        Assert.Equal("Google Maps", evidence.Attribution);
        Assert.Equal(candidate.PlaceId, evidence.SourceReference);
        Assert.Equal(candidate.PlaceId, evidence.Value.GetProperty("placeId").GetString());
        Assert.Empty(EnrichmentPolicy.ValidateEvidence(evidence, observedAt));
    }

    [Fact]
    public void EnrichedPreviewNeverFallsBackToUnassertedStoredLocation()
    {
        var draft = new EnrichedPreviewDraft(
            "Empresa Confirmada",
            "Serviços confirmados",
            null,
            null,
            "Título",
            "Introdução",
            Array.Empty<string>(),
            ["city_not_asserted", "state_not_asserted"],
            true,
            new Dictionary<string, JsonElement>());

        var projection = PreviewPublicContentPolicy.ProjectIdentity(
            "Nome bruto",
            "Segmento bruto",
            "Cidade bruta",
            "Estado bruto",
            draft);

        Assert.Equal("Empresa Confirmada", projection.BusinessName);
        Assert.Equal("Serviços confirmados", projection.Segment);
        Assert.Equal(PreviewPublicContentPolicy.UnconfirmedValue, projection.City);
        Assert.Equal(PreviewPublicContentPolicy.UnconfirmedValue, projection.State);
        Assert.DoesNotContain("bruta", projection.City, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bruto", projection.State, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreviewPolicyFailsClosedForPersonalContactInAnyPublicField()
    {
        var content = new PreviewContentResponse(
            "Empresa Segura",
            "Serviços",
            "Manaus",
            "AM",
            "servicos-v1",
            "Demonstração não oficial.",
            "Uma presença digital clara",
            "Conteúdo provisório.",
            ["WhatsApp (92) 99123-4567"],
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Contains(
            PreviewPublicContentPolicy.Validate(content),
            error => error.StartsWith("placeholderServices", StringComparison.Ordinal));
    }
}
