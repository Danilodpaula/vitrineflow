using Xunit;

public sealed class PreviewTemplateCatalogTests
{
    [Theory]
    [InlineData("Climatização e refrigeração", "climatizacao-v1")]
    [InlineData("Eletricistas e manutenção elétrica", "eletrica-v1")]
    [InlineData("Oficina mecânica", "oficina-v1")]
    [InlineData("Autoelétrica", "oficina-v1")]
    public void SelectMapsPilotSegments(string segment, string expectedKey)
    {
        Assert.Equal(expectedKey, PreviewTemplateCatalog.Select(segment).Key);
    }

    [Fact]
    public void CatalogContainsTheThreeReusablePilotTemplates()
    {
        Assert.Equal(3, PreviewTemplateCatalog.All.Count);
        Assert.All(
            PreviewTemplateCatalog.All,
            template => Assert.Equal(3, template.PlaceholderServices.Count));
    }
}
