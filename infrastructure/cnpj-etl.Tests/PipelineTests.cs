using System.Text;
using System.Text.Json;
using VitrineFlow.CnpjEtl;
using Xunit;

namespace VitrineFlow.CnpjEtl.Tests;

public sealed class PipelineTests
{
    private static readonly DateOnly Today = new(2026, 8, 13);

    [Fact]
    public async Task DryRunFiltersBeforeCrossingEmpresasAndDoesNotCheckpointAsImported()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var options = SyntheticSnapshot.Options(directory.Path, dryRun: true);
        var runner = new CnpjEtlRunner(new NullEtlLog());

        var counters = await runner.RunAsync(options, null, Today, CancellationToken.None);

        Assert.Equal(4, counters.EstablishmentRowsRead);
        Assert.Equal(3, counters.ActiveRows);
        Assert.Equal(1, counters.FilteredRows);
        Assert.Equal(1, counters.CandidatesSelected);
        Assert.Equal(1, counters.DryRunRecords);
        Assert.Equal(1, counters.CompanyRowsRead);
        Assert.Empty(Directory.EnumerateFiles(options.StateDirectory, "completed.sha256", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ImportUsesMinimumContractAndRerunSkipsCompletedHash()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var options = SyntheticSnapshot.Options(directory.Path, dryRun: false);
        var firstImporter = new CapturingImporter();
        var runner = new CnpjEtlRunner(new NullEtlLog());

        var first = await runner.RunAsync(options, firstImporter, Today, CancellationToken.None);

        var payload = Assert.Single(firstImporter.Payloads);
        Assert.Equal("12ABC34501DE35", payload.Cnpj);
        Assert.Equal("EMPRESA SINTÉTICA LTDA", payload.LegalName);
        Assert.Equal("Empresa sintética", payload.TradeName);
        Assert.Equal("4321500", payload.PrimaryCnaeCode);
        Assert.Equal("Instalação e manutenção elétrica", payload.PrimaryCnaeDescription);
        Assert.Equal("MANAUS", payload.City);
        Assert.Equal("AM", payload.State);
        Assert.Equal("02", payload.RegistrationStatusCode);
        Assert.Equal("2026-07-01", payload.ObtainedAt.ToString("yyyy-MM-dd"));
        Assert.Equal(1, first.Imported);

        var checkpointFile = Assert.Single(
            Directory.EnumerateFiles(options.StateDirectory, "completed.sha256", SearchOption.AllDirectories));
        var checkpoint = await File.ReadAllTextAsync(checkpointFile);
        Assert.DoesNotContain(payload.Cnpj, checkpoint, StringComparison.Ordinal);
        Assert.Matches("^[a-f0-9]{64}\\r?\\n$", checkpoint);

        var secondImporter = new CapturingImporter();
        var second = await runner.RunAsync(options, secondImporter, Today, CancellationToken.None);

        Assert.Empty(secondImporter.Payloads);
        Assert.Equal(1, second.AlreadyCompleted);
        Assert.Equal(0, second.Imported);

        var manifestFile = Assert.Single(
            Directory.EnumerateFiles(options.StateDirectory, "manifest.json", SearchOption.AllDirectories));
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(manifestFile));
        Assert.Equal("complete", manifest.RootElement.GetProperty("status").GetString());
        Assert.Matches(
            "^[a-f0-9]{64}$",
            manifest.RootElement.GetProperty("acquisitionManifestFingerprint").GetString());
        Assert.All(
            manifest.RootElement.GetProperty("datasets").EnumerateArray(),
            dataset => Assert.Matches(
                "^[a-f0-9]{64}$",
                dataset.GetProperty("containerSha256").GetString()));
        var manifestText = manifest.RootElement.GetRawText();
        Assert.DoesNotContain(payload.Cnpj, manifestText, StringComparison.Ordinal);
        Assert.DoesNotContain(payload.LegalName, manifestText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc123")]
    [InlineData("abc123\r")]
    public async Task FinalTruncatedCheckpointLineIsRemovedAndRunResumes(string truncatedLine)
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var options = SyntheticSnapshot.Options(directory.Path, dryRun: false);
        var runner = new CnpjEtlRunner(new NullEtlLog());
        await runner.RunAsync(options, new CapturingImporter(), Today, CancellationToken.None);
        var checkpointFile = Assert.Single(
            Directory.EnumerateFiles(options.StateDirectory, "completed.sha256", SearchOption.AllDirectories));
        var completeCheckpoint = await File.ReadAllTextAsync(checkpointFile);
        await File.WriteAllTextAsync(checkpointFile, completeCheckpoint + truncatedLine);

        var importer = new CapturingImporter();
        await runner.RunAsync(options, importer, Today, CancellationToken.None);

        Assert.Empty(importer.Payloads);
        Assert.Equal(completeCheckpoint.Replace("\r\n", "\n", StringComparison.Ordinal),
            await File.ReadAllTextAsync(checkpointFile));
    }

    [Fact]
    public async Task CompleteFinalHashWithoutNewlineIsAcceptedAndNormalized()
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var options = SyntheticSnapshot.Options(directory.Path, dryRun: false);
        var runner = new CnpjEtlRunner(new NullEtlLog());
        await runner.RunAsync(options, new CapturingImporter(), Today, CancellationToken.None);
        var checkpointFile = Assert.Single(
            Directory.EnumerateFiles(options.StateDirectory, "completed.sha256", SearchOption.AllDirectories));
        var hash = (await File.ReadAllTextAsync(checkpointFile)).TrimEnd('\r', '\n');
        await File.WriteAllTextAsync(checkpointFile, hash);

        await runner.RunAsync(options, new CapturingImporter(), Today, CancellationToken.None);

        Assert.Equal(hash + "\n", await File.ReadAllTextAsync(checkpointFile));
    }

    [Theory]
    [InlineData("corrupted-last-line")]
    [InlineData("abc\n{hash}\n")]
    public async Task CheckpointCorruptionBeyondFinalHexPrefixFailsClosed(string corruption)
    {
        using var directory = new TemporaryDirectory();
        SyntheticSnapshot.Write(directory.Path);
        var options = SyntheticSnapshot.Options(directory.Path, dryRun: false);
        var runner = new CnpjEtlRunner(new NullEtlLog());
        await runner.RunAsync(options, new CapturingImporter(), Today, CancellationToken.None);
        var checkpointFile = Assert.Single(
            Directory.EnumerateFiles(options.StateDirectory, "completed.sha256", SearchOption.AllDirectories));
        var hash = (await File.ReadAllTextAsync(checkpointFile)).TrimEnd('\r', '\n');
        await File.WriteAllTextAsync(
            checkpointFile,
            corruption.Replace("{hash}", hash, StringComparison.Ordinal));

        await Assert.ThrowsAsync<SafeEtlException>(() =>
            runner.RunAsync(options, new CapturingImporter(), Today, CancellationToken.None));
    }

    private sealed class CapturingImporter : IRecordImporter
    {
        public List<CnpjImportPayload> Payloads { get; } = new();

        public Task ImportAsync(CnpjImportPayload payload, CancellationToken cancellationToken)
        {
            Payloads.Add(payload);
            return Task.CompletedTask;
        }
    }
}
