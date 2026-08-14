using System.Text.Json;
using Xunit;

public sealed class EnrichmentPolicyTests
{
    private static readonly DateTime ObservedAt = new(2026, 8, 13, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void ContentSourcesAreStrictlyAllowlisted()
    {
        Assert.Equal(
            new[]
            {
                EnrichmentPolicy.ClientAuthorized,
                EnrichmentPolicy.CnpjOpenData,
                EnrichmentPolicy.ObservedWebsite,
                EnrichmentPolicy.OfficialWebsite,
                EnrichmentPolicy.OpenStreetMap,
                EnrichmentPolicy.ValidatedFixture
            },
            EnrichmentPolicy.AllowedContentSources.Order(StringComparer.Ordinal));
        Assert.True(EnrichmentPolicy.IsPersistableSource(EnrichmentPolicy.GooglePlaces));
        Assert.False(EnrichmentPolicy.IsContentSource(EnrichmentPolicy.GooglePlaces));
        Assert.False(EnrichmentPolicy.IsPersistableSource("licensed_search"));
        Assert.False(EnrichmentPolicy.IsPersistableSource("manual_scrape"));
    }

    [Fact]
    public void UnknownPersistentSourceIsRejected()
    {
        var evidence = Official("business_name", "Empresa Segura") with
        {
            SourceType = "licensed_search"
        };

        var errors = EnrichmentPolicy.ValidateEvidence(evidence, ObservedAt);

        Assert.Contains(errors, error => error.Contains("not an allowed persistent"));
    }

    [Fact]
    public void GooglePlacesPersistsOnlyPlaceIdAndScalarMatchMetadata()
    {
        var match = GoogleMatch(new
        {
            placeId = "ChIJ-safe-id",
            matched = true,
            identityConfidence = "high",
            nameSimilarity = 0.96,
            observedAt = ObservedAt
        });
        var content = GoogleMatch(new
        {
            place_id = "ChIJ-safe-id",
            name = "Returned Google content must not persist"
        });

        Assert.Empty(EnrichmentPolicy.ValidateEvidence(match, ObservedAt));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(content, ObservedAt),
            error => error.Contains("metadata property 'name' is not allowed"));

        var composition = EnrichmentComposer.Compose(Request(match), ObservedAt);
        Assert.Single(composition.Evidence);
        Assert.Empty(composition.Fields);
        Assert.Empty(composition.Draft.Assertions);
    }

    [Fact]
    public void GooglePlacesRequiresCanonicalAttributionAndMatchingPlaceIdReference()
    {
        var valid = GoogleMatch(new
        {
            placeId = "ChIJ-safe-id",
            identityConfidence = "medium",
            observedAt = ObservedAt
        });
        var wrongReference = valid with { SourceReference = "ChIJ-another-id" };
        var wrongAttribution = valid with { Attribution = "Provider content copied by operator" };

        Assert.Empty(EnrichmentPolicy.ValidateEvidence(valid, ObservedAt));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(wrongReference, ObservedAt),
            error => error.Contains("sourceReference must exactly match"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(wrongAttribution, ObservedAt),
            error => error.Contains("exact 'Google Maps' attribution"));
    }

    [Fact]
    public void ValidatedFixtureAndObservedWebsiteHaveNarrowHonestSemantics()
    {
        var businessId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var fixture = new EnrichmentFieldEvidence(
            "business_name",
            Json("Empresa de Teste"),
            EnrichmentPolicy.ValidatedFixture,
            $"validated-fixture:{businessId:D}",
            ObservedAt,
            "validated-fixture/1",
            EnrichmentConfidence.High);
        var observedWebsite = new EnrichmentFieldEvidence(
            "website",
            Json("https://empresa.example/"),
            EnrichmentPolicy.ObservedWebsite,
            "https://empresa.example/",
            ObservedAt,
            "website-presence/1",
            EnrichmentConfidence.Low);

        Assert.Empty(EnrichmentPolicy.ValidateEvidence(fixture, ObservedAt));
        Assert.Empty(EnrichmentPolicy.ValidateEvidence(observedWebsite, ObservedAt));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(
                fixture with { SourceReference = "local-fixture:unverified" },
                ObservedAt),
            error => error.Contains("validated-fixture:<business-uuid>"));
        Assert.Contains(
            EnrichmentPolicy.Validate(
                Request(fixture with
                {
                    SourceReference = "validated-fixture:20000000-0000-0000-0000-000000000002"
                }),
                ObservedAt),
            error => error.Contains("must match businessId"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(
                observedWebsite with { Confidence = EnrichmentConfidence.Medium },
                ObservedAt),
            error => error.Contains("reachability alone"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(
                observedWebsite with { Value = Json("https://other.example/") },
                ObservedAt),
            error => error.Contains("exact reachable website URL"));
    }

    [Theory]
    [InlineData("Contato por WhatsApp")]
    [InlineData("Telefone (92) 3232-1212")]
    [InlineData("CPF 123.456.789-00")]
    [InlineData("pessoa@example.com")]
    public void PublicTextRejectsPersonalContactAndCpfLikeData(string value)
    {
        Assert.False(EnrichmentPolicy.IsSafePublicText(value));
    }

    [Fact]
    public void PublicTextAllowsOrdinaryBusinessCopy()
    {
        Assert.True(EnrichmentPolicy.IsSafePublicText(
            "Estrutura demonstrativa para facilitar o primeiro contato comercial."));
    }

    [Theory]
    [InlineData("cpf")]
    [InlineData("socios")]
    [InlineData("owner_email")]
    [InlineData("api_key")]
    public void ProhibitedFieldCategoriesAreRejected(string field)
    {
        var errors = EnrichmentPolicy.ValidateEvidence(Official(field, "segredo"), ObservedAt);

        Assert.Contains(errors, error => error.Contains("prohibited personal"));
    }

    [Fact]
    public void CpfPersonalContactAndCredentialsAreRejectedInsideJson()
    {
        var cpf = Official("description", "Responsável: 529.982.247-25");
        var cpfLike = Official("description", "Cadastro 123.456.789-00");
        var email = Official("description", "Fale diretamente com pessoa@example.com");
        var phone = Official("description", "Ligue para (92) 99123-4567");
        var whatsApp = Official("description", "Atendimento por WhatsApp");
        var credential = Official("description", "api_key=do-not-store");

        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(cpf, ObservedAt),
            error => error.Contains("prohibited CPF"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(cpfLike, ObservedAt),
            error => error.Contains("prohibited CPF"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(email, ObservedAt),
            error => error.Contains("prohibited CPF"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(phone, ObservedAt),
            error => error.Contains("prohibited CPF"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(whatsApp, ObservedAt),
            error => error.Contains("prohibited CPF"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(credential, ObservedAt),
            error => error.Contains("prohibited CPF"));
    }

    [Fact]
    public void ClientAuthorizedEvidenceRequiresReferenceAndDate()
    {
        var missingAuthorization = ClientAuthorized("description", "Descrição aprovada") with
        {
            AuthorizationReference = null,
            AuthorizedAt = null
        };

        var errors = EnrichmentPolicy.ValidateEvidence(missingAuthorization, ObservedAt);

        Assert.Contains("authorizationReference is required.", errors);
        Assert.Contains("authorizedAt is required for client_authorized evidence.", errors);
        Assert.Empty(EnrichmentPolicy.ValidateEvidence(
            ClientAuthorized("description", "Descrição aprovada"),
            ObservedAt));
    }

    [Theory]
    [InlineData("assets")]
    [InlineData("reviews")]
    [InlineData("photos")]
    [InlineData("testimonials")]
    public void AssetsAndReviewsRequireClientAuthorizationAndLicense(string field)
    {
        var untrusted = Official(field, new[] { "conteúdo" });
        var unlicensed = ClientAuthorized(field, new[] { "conteúdo aprovado" }) with
        {
            LicenseReference = null
        };
        var licensed = ClientAuthorized(field, new[] { "conteúdo aprovado" }) with
        {
            LicenseReference = "contract://asset-license/2026-08"
        };

        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(untrusted, ObservedAt),
            error => error.Contains("may only use client_authorized"));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(unlicensed, ObservedAt),
            error => error == "licenseReference is required.");
        Assert.Empty(EnrichmentPolicy.ValidateEvidence(licensed, ObservedAt));
    }

    [Fact]
    public void OpenStreetMapRequiresAllowedFieldCanonicalReferenceAndAttribution()
    {
        var incomplete = new EnrichmentFieldEvidence(
            "location",
            Json("Manaus, AM"),
            EnrichmentPolicy.OpenStreetMap,
            "https://nominatim.openstreetmap.org/search",
            ObservedAt,
            "osm-extractor/1");
        var allowed = incomplete with
        {
            SourceReference = "https://www.openstreetmap.org/node/42",
            Attribution = "© OpenStreetMap contributors",
            LicenseReference = "https://www.openstreetmap.org/copyright"
        };
        var disallowedField = allowed with { Field = "website" };

        var errors = EnrichmentPolicy.ValidateEvidence(incomplete, ObservedAt);
        Assert.Contains(errors, error => error.Contains("canonical node"));
        Assert.Contains(errors, error => error.Contains("exact '© OpenStreetMap contributors'"));
        Assert.Contains(errors, error => error.Contains("copyright/license"));
        Assert.Empty(EnrichmentPolicy.ValidateEvidence(allowed, ObservedAt));
        Assert.Contains(
            EnrichmentPolicy.ValidateEvidence(disallowedField, ObservedAt),
            error => error.Contains("not allowed for sourceType 'openstreetmap'"));
    }

    [Fact]
    public void ConflictingTrustedValuesAreBlockedAndNeverBecomeDraftAssertions()
    {
        var request = Request(
            Official("business_name", "Empresa Um", EnrichmentConfidence.High),
            ClientAuthorized("business_name", "Empresa Dois", EnrichmentConfidence.High));

        var composition = EnrichmentComposer.Compose(request, ObservedAt);
        var field = Assert.Single(composition.Fields);

        Assert.Equal(EnrichmentConfidence.Blocked, field.Confidence);
        Assert.True(field.HasConflict);
        Assert.False(field.IsAssertion);
        Assert.Null(field.Value);
        Assert.Null(composition.Draft.BusinessName);
        Assert.False(composition.Draft.CanComposeAutomatically);
        Assert.DoesNotContain("business_name", composition.Draft.Assertions.Keys);
        Assert.Single(composition.Conflicts);
    }

    [Theory]
    [InlineData(EnrichmentConfidence.Low)]
    [InlineData(EnrichmentConfidence.Blocked)]
    public void LowAndBlockedCandidatesNeverBecomeAssertions(EnrichmentConfidence confidence)
    {
        var composition = EnrichmentComposer.Compose(
            Request(Official("segment", "Serviços", confidence)),
            ObservedAt);
        var field = Assert.Single(composition.Fields);

        Assert.Equal(confidence, field.Confidence);
        Assert.False(field.IsAssertion);
        Assert.Null(field.Value);
        Assert.Null(composition.Draft.Segment);
        Assert.Empty(composition.Draft.Assertions);
    }

    [Fact]
    public void IndependentMediumSourcesCorroborateAHighConfidenceAssertion()
    {
        var request = Request(
            Official("business_name", "Empresa Árvore"),
            Cnpj("business_name", "EMPRESA ARVORE"));

        var composition = EnrichmentComposer.Compose(request, ObservedAt);
        var field = Assert.Single(composition.Fields);

        Assert.Equal(EnrichmentConfidence.High, field.Confidence);
        Assert.True(field.IsAssertion);
        Assert.False(field.HasConflict);
        Assert.Equal(2, field.Provenance.Count);
        Assert.Equal("Empresa Árvore", composition.Draft.BusinessName);
    }

    [Fact]
    public void ContentFingerprintIsStableAcrossEvidenceOrdering()
    {
        var businessId = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var name = Official("business_name", "Empresa Segura");
        var segment = Official("segment", "Serviços locais");
        var first = new EnrichmentRunRequest(
            businessId,
            "run-1",
            new[] { name, segment },
            "test");
        var second = first with
        {
            IdempotencyKey = "another-key",
            Evidence = new[] { segment, name }
        };

        Assert.Equal(
            EnrichmentPolicy.ComputeContentFingerprint(first),
            EnrichmentPolicy.ComputeContentFingerprint(second));
    }

    [Fact]
    public void ContentFingerprintChangesWhenPersistedJsonChanges()
    {
        var first = Request(Official("description", "Entrega A-B"));
        var second = first with
        {
            Evidence = new[] { Official("description", "Entrega A B") }
        };

        Assert.NotEqual(
            EnrichmentPolicy.ComputeContentFingerprint(first),
            EnrichmentPolicy.ComputeContentFingerprint(second));
    }

    [Fact]
    public void SafeDraftUsesOnlyMediumOrHighResolvedValues()
    {
        var request = Request(
            Official("business_name", "Empresa Segura"),
            Official("segment", "Consultoria"),
            Official("services", new[] { "Diagnóstico", "Implantação" }),
            Official("description", "Texto ainda incerto", EnrichmentConfidence.Low));

        var draft = EnrichmentComposer.Compose(request, ObservedAt).Draft;

        Assert.True(draft.CanComposeAutomatically);
        Assert.Equal("Empresa Segura", draft.BusinessName);
        Assert.Equal(new[] { "Diagnóstico", "Implantação" }, draft.Services);
        Assert.DoesNotContain("description", draft.Assertions.Keys);
        Assert.Contains("description_not_asserted", draft.OmittedSections);
        Assert.Contains("personal_contacts_not_collected", draft.OmittedSections);
    }

    private static EnrichmentRunRequest Request(params EnrichmentFieldEvidence[] evidence) => new(
        Guid.Parse("10000000-0000-0000-0000-000000000001"),
        "test-enrichment-run",
        evidence,
        "policy-tests");

    private static EnrichmentFieldEvidence Official(
        string field,
        object value,
        EnrichmentConfidence confidence = EnrichmentConfidence.Medium) => new(
        field,
        Json(value),
        EnrichmentPolicy.OfficialWebsite,
        "https://empresa.example/sobre",
        ObservedAt,
        "official-site-extractor/1",
        confidence);

    private static EnrichmentFieldEvidence Cnpj(
        string field,
        object value,
        EnrichmentConfidence confidence = EnrichmentConfidence.Medium) => new(
        field,
        Json(value),
        EnrichmentPolicy.CnpjOpenData,
        "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
        ObservedAt,
        "cnpj-open-data-extractor/1",
        confidence);

    private static EnrichmentFieldEvidence ClientAuthorized(
        string field,
        object value,
        EnrichmentConfidence confidence = EnrichmentConfidence.Medium) => new(
        field,
        Json(value),
        EnrichmentPolicy.ClientAuthorized,
        "client-submission://2026-08-13",
        ObservedAt,
        "client-submission-extractor/1",
        confidence,
        AuthorizationReference: "authorization://contract/42",
        AuthorizedAt: ObservedAt.AddDays(-1));

    private static EnrichmentFieldEvidence GoogleMatch(object value) => new(
        EnrichmentPolicy.GooglePlaceMatchField,
        Json(value),
        EnrichmentPolicy.GooglePlaces,
        "ChIJ-safe-id",
        ObservedAt,
        "google-place-matcher/1",
        Attribution: "Google Maps");

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);
}
