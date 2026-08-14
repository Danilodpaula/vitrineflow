using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Xunit;

public sealed class RealSourcePolicyTests
{
    [Fact]
    public void RealSourcesFailClosedByDefault()
    {
        var configuration = Configuration();

        Assert.False(RealSourcePolicy.IsEnabled(configuration));
        Assert.False(RealSourcePolicy.IsOpenStreetMapReady(configuration));
        Assert.False(RealSourcePolicy.IsLicensedSearchReady(configuration));
        Assert.Contains(
            RealSourcePolicy.ValidateCnpjImport(ValidCnpjRequest(), configuration),
            error => error.Contains("disabled"));
    }

    [Fact]
    public void CnpjReadinessRequiresDedicatedImportCredential()
    {
        var generalOnly = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:Enabled"] = "true",
            ["Automation:ApiKey"] = new string('a', 32)
        });
        var dedicated = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:Enabled"] = "true",
            ["Automation:ApiKey"] = new string('a', 32),
            [AutomationAuthorization.CnpjImportConfigurationKey] = new string('c', 32)
        });

        Assert.False(RealSourcePolicy.IsCnpjOpenDataReady(generalOnly));
        Assert.True(RealSourcePolicy.IsCnpjOpenDataReady(dedicated));
    }

    [Fact]
    public void ActiveOfficialCnpjRecordCanBeAdaptedWithoutPersonalData()
    {
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:Enabled"] = "true"
        });
        var request = ValidCnpjRequest();

        Assert.Empty(RealSourcePolicy.ValidateCnpjImport(request, configuration));

        var adapted = RealSourcePolicy.ToBusinessImport(request);
        Assert.False(adapted.IsFictitious);
        Assert.Equal(RealSourcePolicy.CnpjOpenData, adapted.SourceType);
        Assert.Equal("12345678000195", adapted.ExternalId);
        Assert.Equal("Empresa sintética", adapted.DisplayName);
        Assert.DoesNotContain("socio", JsonSerializer.Serialize(adapted), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("12.345.678/0001-95", true)]
    [InlineData("12.345.678/0001-94", false)]
    [InlineData("11.111.111/1111-11", false)]
    [InlineData("", false)]
    [InlineData("12.ABC.345/01DE-35", true)]
    [InlineData("12.abc.345/01de-35", true)]
    [InlineData("12.ABC.345/01DE-34", false)]
    [InlineData("12.ABC.345/01DE-X5", false)]
    [InlineData("12.ABC.345/01D@-35", false)]
    public void CnpjValidationSupportsNumericAndAlphanumericFormats(string value, bool expected)
    {
        Assert.Equal(expected, RealSourcePolicy.IsValidCnpj(value));
    }

    [Fact]
    public void AlphanumericCnpjIsStoredInCanonicalUppercaseForm()
    {
        var request = ValidCnpjRequest() with { Cnpj = "12.abc.345/01de-35" };

        var adapted = RealSourcePolicy.ToBusinessImport(request);
        var normalized = BusinessImportPolicy.Normalize(adapted);

        Assert.Equal("12ABC34501DE35", adapted.ExternalId);
        Assert.Equal("12ABC34501DE35", normalized.ExternalId);
    }

    [Theory]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/", true)]
    [InlineData("https://arquivos.receitafederal.gov.br/cnpj/dados_abertos_cnpj/2026-01", true)]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/Socios0.zip", false)]
    [InlineData("http://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/", false)]
    [InlineData("https://user@arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/", false)]
    [InlineData("https://arquivos.receitafederal.gov.br:444/dados/cnpj/dados_abertos_cnpj/2026-01/", false)]
    [InlineData("https://arquivos.receitafederal.gov.br.evil.example/dados/cnpj/dados_abertos_cnpj/2026-01/", false)]
    [InlineData("https://example.com/dados/cnpj/dados_abertos_cnpj/2026-01/", false)]
    public void CnpjSourceUrlUsesExactOfficialAllowlist(string value, bool expected)
    {
        Assert.Equal(expected, RealSourcePolicy.IsOfficialCnpjSourceUrl(value));
    }

    [Fact]
    public void GenericImportCannotClaimOfficialCnpjProvenance()
    {
        var adapted = RealSourcePolicy.ToBusinessImport(ValidCnpjRequest());

        Assert.NotEmpty(BusinessImportPolicy.Validate(adapted));
        Assert.Empty(BusinessImportPolicy.Validate(adapted, allowOfficialRealSource: true));
    }

    [Fact]
    public void OfficialBusinessCanEnterGeneralQualificationDiagnosisAndPreviewFlow()
    {
        var imported = RealSourcePolicy.ToBusinessImport(ValidCnpjRequest());

        Assert.False(imported.IsFictitious);
        Assert.True(BusinessReadScopePolicy.Includes(BusinessReadScope.All, imported.IsFictitious));
        Assert.False(BusinessReadScopePolicy.Includes(
            BusinessReadScope.FictitiousOnly,
            imported.IsFictitious));

        Assert.True(WebsitePresencePolicy.TryNormalizeWebsiteUrl(
            "https://empresa.example/",
            out var website,
            out _,
            out _));
        Assert.Equal("empresa.example", website!.Host);

        var qualification = LeadQualificationEngine.Evaluate(new LeadQualificationInput(
            imported.ExternalId!,
            imported.DisplayName,
            imported.Segment,
            IsActive: true,
            YearsInOperation: 3,
            HasVisibleCommercialStructure: true,
            OffersHighValueOrRecurringServices: true,
            HasPreviousBrandOrDigitalInvestment: false,
            HasOrganizedCommercialChannels: true,
            HasRecentPublicActivity: true,
            HasOwnWebsite: true,
            WebsiteWorksWellOnMobile: false,
            WebsiteIsSlowOrHardToNavigate: true,
            HasBrokenLinks: true,
            HasVisibleContactOrQuote: false,
            HasFragmentedOrInconsistentInformation: true,
            HasUsefulContentWithAuthorizationPotential: true,
            HasPublicCommercialContact: true,
            ProblemHasDemonstrableEvidence: true,
            DecisionLikelyConcentrated: false,
            ScopeFitsControlledPackage: true,
            HumanReviewedQualification: true,
            HumanConfirmedCommercialChannel: true));

        Assert.True(qualification.Decision.CanEnterPreviewQueue);
        Assert.Equal("eletrica-v1", PreviewTemplateCatalog.Select(imported.Segment).Key);
    }

    [Fact]
    public void ProviderEndpointsArePinnedToExactHostsAndPaths()
    {
        var allowed = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:OpenStreetMapEndpoint"] = "https://nominatim.openstreetmap.org/search",
            ["Search:Endpoint"] = "https://api.search.brave.com/res/v1/web/search"
        });
        var rejected = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:OpenStreetMapEndpoint"] = "https://nominatim.openstreetmap.org.evil.example/search",
            ["Search:Endpoint"] = "https://api.search.brave.com.evil.example/res/v1/web/search"
        });
        var modified = Configuration(new Dictionary<string, string?>
        {
            ["RealSources:OpenStreetMapEndpoint"] = "https://nominatim.openstreetmap.org/search?format=json",
            ["Search:Endpoint"] = "https://api.search.brave.com:444/res/v1/web/search"
        });

        Assert.True(RealSourcePolicy.TryGetOpenStreetMapEndpoint(allowed, out _));
        Assert.True(RealSourcePolicy.TryGetBraveEndpoint(allowed, out _));
        Assert.False(RealSourcePolicy.TryGetOpenStreetMapEndpoint(rejected, out _));
        Assert.False(RealSourcePolicy.TryGetBraveEndpoint(rejected, out _));
        Assert.False(RealSourcePolicy.TryGetOpenStreetMapEndpoint(modified, out _));
        Assert.False(RealSourcePolicy.TryGetBraveEndpoint(modified, out _));
    }

    [Fact]
    public void OpenStreetMapResponseKeepsTraceableIdsAndCoordinates()
    {
        using var json = JsonDocument.Parse(
            """
            [{
              "place_id": 42,
              "osm_type": "node",
              "osm_id": 99,
              "display_name": "Empresa sintética, Manaus",
              "lat": "-3.1190",
              "lon": "-60.0217",
              "category": "office",
              "type": "company"
            }]
            """);

        var candidate = Assert.Single(RealSourceEndpoints.ParseOpenStreetMapCandidates(json));
        Assert.Equal(42, candidate.PlaceId);
        Assert.Equal(-3.1190m, candidate.Latitude);
        Assert.Equal("https://www.openstreetmap.org/node/99", candidate.SourceUrl);
    }

    [Fact]
    public void LicensedSearchReturnsUniquePublicDomainsWithoutSnippets()
    {
        using var json = JsonDocument.Parse(
            """
            {
              "web": {
                "results": [
                  { "title": "Empresa sintética", "url": "https://example.com/contato", "description": "ignored" },
                  { "title": "Duplicado", "url": "https://example.com/sobre" },
                  { "title": "IP", "url": "http://127.0.0.1/private" },
                  { "title": "Outro", "url": "https://example.org/" }
                ]
              }
            }
            """);

        var candidates = RealSourceEndpoints.ParseDomainCandidates(json);

        Assert.Equal(2, candidates.Count);
        Assert.Equal(new[] { "example.com", "example.org" }, candidates.Select(item => item.Domain));
        Assert.DoesNotContain("ignored", JsonSerializer.Serialize(candidates));
    }

    private static CnpjOpenDataImportRequest ValidCnpjRequest() => new(
        "12.345.678/0001-95",
        "EMPRESA SINTÉTICA LTDA",
        "Empresa sintética",
        "4321500",
        "Instalação e manutenção elétrica",
        "Manaus",
        "AM",
        "02",
        DateOnly.FromDateTime(DateTime.UtcNow),
        "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-01/");

    private static IConfiguration Configuration(IReadOnlyDictionary<string, string?>? values = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? new Dictionary<string, string?>())
            .Build();
}
