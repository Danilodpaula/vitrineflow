using VitrineFlow.CnpjEtl;
using Xunit;

namespace VitrineFlow.CnpjEtl.Tests;

public sealed class SourceAndParsingTests
{
    private static readonly DateOnly Today = new(2026, 8, 13);

    [Theory]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/")]
    [InlineData("https://arquivos.receitafederal.gov.br/cnpj/dados_abertos_cnpj/2026-07")]
    public void OfficialMonthlyRootsAreCanonicalized(string value)
    {
        var source = OfficialSnapshotSource.Parse(value, "2026-07", Today);

        Assert.Equal("2026-07", source.Competence);
        Assert.Equal(
            value.Contains("/dados/", StringComparison.Ordinal)
                ? "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/"
                : "https://arquivos.receitafederal.gov.br/cnpj/dados_abertos_cnpj/2026-07/",
            source.CanonicalUrl);
    }

    [Theory]
    [InlineData("http://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/")]
    [InlineData("https://example.com/dados/cnpj/dados_abertos_cnpj/2026-07/")]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/Empresas0.zip")]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/?download=1")]
    [InlineData("https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-09/")]
    public void NonOfficialOrNonMonthlySourcesAreRejected(string value)
    {
        Assert.Throws<SafeEtlException>(() =>
            OfficialSnapshotSource.Parse(value, value.Contains("2026-09") ? "2026-09" : "2026-07", Today));
    }

    [Fact]
    public void SourceCompetenceMustMatchCommandLineCompetence()
    {
        Assert.Throws<SafeEtlException>(() =>
            OfficialSnapshotSource.Parse(
                "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
                "2026-06",
                Today));
    }

    [Fact]
    public void CommandLineRequiresAcquisitionManifestAndDefaultsToDedicatedCnpjKey()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.WriteEmptyRequiredCsvFiles(directory.Path);
        var options = CommandLineOptions.Parse(
        [
            "--snapshot-dir", directory.Path,
            "--acquisition-manifest", System.IO.Path.Combine(directory.Path, "acquisition-manifest.json"),
            "--competence", "2026-07",
            "--source-url", "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
            "--ufs", "AM",
            "--municipalities", "Manaus",
            "--cnaes", "4321500",
            "--dry-run"
        ], Today);

        Assert.Equal("VITRINEFLOW_CNPJ_IMPORT_API_KEY", options.CnpjImportKeyEnvironmentVariable);
        Assert.EndsWith("acquisition-manifest.json", options.AcquisitionManifestPath, StringComparison.Ordinal);
    }

    [Fact]
    public void CsvParserSelectsQuotedFieldsWithoutAllocatingTheOthers()
    {
        var fields = CsvRowParser.SelectFields(
            "\"12ABC345\";\"ignorado\";\"Razão; \"\"especial\"\"\";\"fim\"",
            0,
            2);

        Assert.Equal("12ABC345", fields[0]);
        Assert.Equal("Razão; \"especial\"", fields[1]);
    }

    [Theory]
    [InlineData("12.345.678/0001-95", true)]
    [InlineData("12.ABC.345/01DE-35", true)]
    [InlineData("12.abc.345/01de-35", true)]
    [InlineData("12.ABC.345/01DE-34", false)]
    [InlineData("11.111.111/1111-11", false)]
    public void CnpjValidationSupportsNumericAndAlphanumericValues(string value, bool expected)
    {
        Assert.Equal(expected, Cnpj.IsValid(value));
    }
}
