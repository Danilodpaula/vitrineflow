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

        Assert.Contains(errors, error => error.Contains("controlled import"));
    }

    [Fact]
    public void InvalidSourceUrl_IsRejectedClearly()
    {
        var errors = BusinessImportPolicy.Validate(ValidRequest() with { SourceUrl = "not-a-url" });

        Assert.Contains(errors, error => error.StartsWith("sourceUrl must be"));
    }

    private static CreateTestBusinessRequest ValidRequest() => new(
        "Empresa fictícia importada",
        "Climatização e refrigeração",
        "Manaus",
        "AM",
        "Dataset local fictício",
        DateOnly.FromDateTime(DateTime.UtcNow));
}
