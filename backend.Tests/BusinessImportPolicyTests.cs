using Xunit;

public sealed class BusinessImportPolicyTests
{
    [Theory]
    [InlineData(null, BusinessImportPolicy.FictitiousDataset)]
    [InlineData(" FICTITIOUS_DATASET ", BusinessImportPolicy.FictitiousDataset)]
    [InlineData("manual_validated", BusinessImportPolicy.ManualValidated)]
    public void NormalizeSourceType_UsesCanonicalValue(string? input, string expected)
    {
        Assert.Equal(expected, BusinessImportPolicy.NormalizeSourceType(input));
    }

    [Fact]
    public void ValidFictitiousImport_HasNoValidationErrors()
    {
        Assert.Empty(BusinessImportPolicy.Validate(ValidRequest()));
    }

    [Fact]
    public void InvalidSourceType_IsRejectedClearly()
    {
        var errors = BusinessImportPolicy.Validate(ValidRequest() with { SourceType = "unreviewed_scraper" });

        Assert.Contains(errors, error => error.StartsWith("sourceType must be"));
    }

    [Fact]
    public void RealRecord_IsRejectedUntilARealSourceAllowlistExists()
    {
        var errors = BusinessImportPolicy.Validate(ValidRequest() with { IsFictitious = false });

        Assert.Contains(errors, error => error.Contains("dedicated official-source endpoint"));
    }

    [Fact]
    public void InvalidSourceUrl_IsRejectedClearly()
    {
        var errors = BusinessImportPolicy.Validate(ValidRequest() with { SourceUrl = "not-a-url" });

        Assert.Contains(errors, error => error.StartsWith("sourceUrl must be"));
    }

    [Fact]
    public void Normalize_CreatesStableIdentityKeysAndCanonicalFields()
    {
        var normalized = BusinessImportPolicy.Normalize(ValidRequest() with
        {
            DisplayName = "  Oficina   São-José  ",
            Segment = "  Climatização  e   Refrigeração ",
            City = " Manaus ",
            State = " am ",
            ExternalId = "  CRM-0042  "
        });

        Assert.Equal("Oficina São-José", normalized.DisplayName);
        Assert.Equal("AM", normalized.State);
        Assert.Equal("crm-0042", normalized.ExternalId);
        Assert.Equal("oficina sao jose", normalized.NormalizedName);
        Assert.Equal("climatizacao e refrigeracao", normalized.NormalizedSegment);
    }

    [Theory]
    [InlineData("Clima São José", "clima sao jose")]
    [InlineData(" CLIMA---SÃO   JOSÉ ", "clima sao jose")]
    public void NormalizeIdentityKey_CollapsesEquivalentNames(string value, string expected)
    {
        Assert.Equal(expected, BusinessImportPolicy.NormalizeIdentityKey(value));
    }

    private static CreateTestBusinessRequest ValidRequest() => new(
        "Empresa fictícia importada",
        "Climatização e refrigeração",
        "Manaus",
        "AM",
        "Dataset local fictício",
        DateOnly.FromDateTime(DateTime.UtcNow));
}
