using System.IO.Compression;
using System.Text;
using VitrineFlow.CnpjEtl;
using Xunit;

namespace VitrineFlow.CnpjEtl.Tests;

public sealed class DatasetCatalogTests
{
    [Fact]
    public async Task DiscoveryNeverOpensSociosArchive()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.WriteEmptyRequiredCsvFiles(directory.Path);
        File.WriteAllText(System.IO.Path.Combine(directory.Path, "Socios0.zip"), "não é um ZIP");

        var acquisition = await VerifyManifest(directory.Path);
        var catalog = DatasetCatalog.Discover(acquisition);

        Assert.Equal(1, catalog.IgnoredFiles);
        Assert.Single(catalog[DatasetKind.Empresas]);
        Assert.Single(catalog[DatasetKind.Estabelecimentos]);
        Assert.Single(catalog[DatasetKind.Cnaes]);
        Assert.Single(catalog[DatasetKind.Municipios]);
        Assert.DoesNotContain(
            catalog.ManifestEntries,
            entry => entry.ContainerName.Contains("Socio", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task SelectedZipOpensOnlyEntryOfItsDeclaredDataset()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.WriteEmptyRequiredCsvFiles(directory.Path, includeEmpresas: false);
        var zipPath = System.IO.Path.Combine(directory.Path, "Empresas0.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            WriteEntry(archive, "K3241.K03200Y0.EMPRECSV", "\"12345678\";\"EMPRESA\"");
            WriteEntry(archive, "Socios.csv", "CONTEÚDO PROIBIDO");
        }
        SyntheticSnapshot.WriteAcquisitionManifest(directory.Path);

        var acquisition = await VerifyManifest(directory.Path);
        var catalog = DatasetCatalog.Discover(acquisition);
        var empresas = Assert.Single(catalog[DatasetKind.Empresas]);

        Assert.Contains("EMPRECSV", empresas.EntryName, StringComparison.Ordinal);
        Assert.DoesNotContain(
            catalog.ManifestEntries,
            entry => entry.EntryName?.Contains("Socio", StringComparison.OrdinalIgnoreCase) == true);
    }

    private static Task<VerifiedAcquisitionManifest> VerifyManifest(string directory) =>
        AcquisitionManifest.LoadAndVerifyAsync(
            System.IO.Path.Combine(directory, "acquisition-manifest.json"),
            directory,
            "2026-07",
            "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
            CancellationToken.None);

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open(), Encoding.Latin1);
        writer.Write(content);
    }
}
