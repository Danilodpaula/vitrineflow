using System.Security.Cryptography;
using System.Text.Json.Nodes;
using VitrineFlow.CnpjEtl;
using Xunit;

namespace VitrineFlow.CnpjEtl.Tests;

public sealed class AcquisitionManifestTests
{
    private const string SourceUrl =
        "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/";

    [Fact]
    public async Task ExplicitManifestVerifiesAllAllowedFilesAndNeverIncludesSocios()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);

        var verified = await Verify(directory.Path);

        Assert.Equal(4, verified.Files.Count);
        Assert.All(verified.Files, file => Assert.Matches("^[a-f0-9]{64}$", file.Sha256));
        Assert.DoesNotContain(
            verified.Files,
            file => file.Name.Contains("Socio", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ManifestMustMatchOfficialUrlAndCompetence()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        SyntheticSnapshot.WriteAcquisitionManifest(directory.Path, competence: "2026-06");

        await Assert.ThrowsAsync<SafeEtlException>(() => Verify(directory.Path));
    }

    [Fact]
    public async Task ChangedFileIsRejectedBeforeCatalogDiscovery()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var path = System.IO.Path.Combine(directory.Path, "Empresas0.csv");
        var bytes = await File.ReadAllBytesAsync(path);
        bytes[0] ^= 1;
        await File.WriteAllBytesAsync(path, bytes);

        await Assert.ThrowsAsync<SafeEtlException>(() => Verify(directory.Path));
    }

    [Fact]
    public async Task UnlistedAllowedFileIsRejected()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        await File.WriteAllTextAsync(
            System.IO.Path.Combine(directory.Path, "Empresas1.csv"),
            "arquivo não declarado");

        await Assert.ThrowsAsync<SafeEtlException>(() => Verify(directory.Path));
    }

    [Fact]
    public async Task ManifestCannotDeclareSocios()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var manifestPath = System.IO.Path.Combine(directory.Path, "acquisition-manifest.json");
        var manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        var sociosPath = System.IO.Path.Combine(directory.Path, "Socios0.csv");
        manifest["files"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "Socios0.csv",
            ["length"] = new FileInfo(sociosPath).Length,
            ["sha256"] = Convert.ToHexString(
                SHA256.HashData(await File.ReadAllBytesAsync(sociosPath))).ToLowerInvariant()
        });
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());

        await Assert.ThrowsAsync<SafeEtlException>(() => Verify(directory.Path));
    }

    private static Task<VerifiedAcquisitionManifest> Verify(string directory) =>
        AcquisitionManifest.LoadAndVerifyAsync(
            System.IO.Path.Combine(directory, "acquisition-manifest.json"),
            directory,
            "2026-07",
            SourceUrl,
            CancellationToken.None);
}
