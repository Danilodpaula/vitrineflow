using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VitrineFlow.CnpjEtl;

public sealed class CheckpointStore : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly string _manifestPath;
    private readonly string _completedPath;
    private readonly FileStream _lock;
    private readonly HashSet<string> _completedHashes;

    private CheckpointStore(
        string manifestPath,
        string completedPath,
        FileStream runLock,
        HashSet<string> completedHashes,
        RunManifest manifest)
    {
        _manifestPath = manifestPath;
        _completedPath = completedPath;
        _lock = runLock;
        _completedHashes = completedHashes;
        Manifest = manifest;
    }

    public RunManifest Manifest { get; }

    public static async Task<CheckpointStore> OpenAsync(
        EtlOptions options,
        string filterFingerprint,
        string acquisitionManifestFingerprint,
        IReadOnlyList<DatasetManifestEntry> datasets,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        var runDirectory = Path.Combine(options.StateDirectory, options.Competence, filterFingerprint);
        Directory.CreateDirectory(runDirectory);
        FileStream runLock;
        try
        {
            runLock = new FileStream(
                Path.Combine(runDirectory, "run.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                1,
                FileOptions.DeleteOnClose);
        }
        catch (IOException exception)
        {
            throw new SafeEtlException("Já existe uma execução ativa para esta competência e estes filtros.", exception);
        }

        try
        {
            var manifestPath = Path.Combine(runDirectory, "manifest.json");
            var completedPath = Path.Combine(runDirectory, "completed.sha256");
            RunManifest manifest;
            if (File.Exists(manifestPath))
            {
                try
                {
                    await using var stream = File.OpenRead(manifestPath);
                    manifest = await JsonSerializer.DeserializeAsync<RunManifest>(
                            stream,
                            JsonOptions,
                            cancellationToken)
                        ?? throw new SafeEtlException("O manifesto existente está vazio.");
                }
                catch (JsonException exception)
                {
                    throw new SafeEtlException("O manifesto existente está inválido.", exception);
                }

                ValidateExistingManifest(
                    manifest,
                    options,
                    filterFingerprint,
                    acquisitionManifestFingerprint,
                    datasets);
                if (options.ObtainedAt is not null && options.ObtainedAt != manifest.ObtainedAt)
                {
                    throw new SafeEtlException(
                        "--obtained-at diverge do manifesto; use o valor original ou outro diretório de estado.");
                }
            }
            else
            {
                manifest = new RunManifest
                {
                    Competence = options.Competence,
                    SourceUrl = options.SourceUrl,
                    Endpoint = options.Endpoint?.ToString(),
                    FilterFingerprint = filterFingerprint,
                    AcquisitionManifestFingerprint = acquisitionManifestFingerprint,
                    ObtainedAt = options.ObtainedAt ?? today,
                    Datasets = datasets,
                    Status = "created",
                    DryRun = options.DryRun,
                    StartedAtUtc = DateTimeOffset.UtcNow
                };
            }

            var completedHashes = LoadCompletedHashes(completedPath);
            manifest.Status = "running";
            manifest.DryRun = options.DryRun;
            manifest.StartedAtUtc = DateTimeOffset.UtcNow;
            manifest.FinishedAtUtc = null;
            manifest.Counters = new EtlCounters();

            var store = new CheckpointStore(
                manifestPath,
                completedPath,
                runLock,
                completedHashes,
                manifest);
            await store.SaveManifestAsync(cancellationToken);
            return store;
        }
        catch
        {
            runLock.Dispose();
            throw;
        }
    }

    public bool IsCompleted(string cnpj) => _completedHashes.Contains(ComputeIdentifierHash(cnpj));

    public static string ComputeIdentifierHash(string cnpj) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Cnpj.Normalize(cnpj)))).ToLowerInvariant();

    public void MarkCompleted(string cnpj)
    {
        var hash = ComputeIdentifierHash(cnpj);
        if (_completedHashes.Contains(hash))
        {
            return;
        }

        var bytes = Encoding.ASCII.GetBytes(hash + "\n");
        using var stream = new FileStream(
            _completedPath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.Read,
            4096,
            FileOptions.WriteThrough);
        stream.Write(bytes);
        stream.Flush(flushToDisk: true);
        _completedHashes.Add(hash);
    }

    public async Task FinishAsync(string status, EtlCounters counters, CancellationToken cancellationToken)
    {
        Manifest.Status = status;
        Manifest.FinishedAtUtc = DateTimeOffset.UtcNow;
        Manifest.Counters = counters;
        await SaveManifestAsync(cancellationToken);
    }

    public void Dispose() => _lock.Dispose();

    private static HashSet<string> LoadCompletedHashes(string path)
    {
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return hashes;
        }

        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.ReadWrite,
            FileShare.Read,
            16 * 1024,
            FileOptions.SequentialScan);
        if (stream.Length == 0)
        {
            return hashes;
        }

        stream.Position = stream.Length - 1;
        var finalByte = stream.ReadByte();
        var endsWithNewline = finalByte == (byte)'\n';
        var endsWithCarriageReturn = finalByte == (byte)'\r';
        stream.Position = 0;

        long? truncateAt = null;
        var appendNewline = false;
        using (var reader = new StreamReader(
                   stream,
                   Encoding.ASCII,
                   detectEncodingFromByteOrderMarks: false,
                   bufferSize: 16 * 1024,
                   leaveOpen: true))
        {
            var line = reader.ReadLine();
            while (line is not null)
            {
                var next = reader.ReadLine();
                var isLast = next is null;
                if (line.Length == 64 && line.All(char.IsAsciiHexDigit))
                {
                    hashes.Add(line.ToLowerInvariant());
                    if (isLast && !endsWithNewline)
                    {
                        appendNewline = true;
                    }
                }
                else if (isLast
                         && !endsWithNewline
                         && line.Length is > 0 and < 64
                         && line.All(char.IsAsciiHexDigit))
                {
                    truncateAt = stream.Length
                        - Encoding.ASCII.GetByteCount(line)
                        - (endsWithCarriageReturn ? 1 : 0);
                }
                else
                {
                    throw new SafeEtlException("O arquivo de checkpoint está corrompido.");
                }

                line = next;
            }
        }

        if (truncateAt is not null)
        {
            stream.SetLength(truncateAt.Value);
            stream.Flush(flushToDisk: true);
        }
        else if (appendNewline)
        {
            stream.Position = stream.Length;
            stream.WriteByte((byte)'\n');
            stream.Flush(flushToDisk: true);
        }

        return hashes;
    }

    private static void ValidateExistingManifest(
        RunManifest manifest,
        EtlOptions options,
        string filterFingerprint,
        string acquisitionManifestFingerprint,
        IReadOnlyList<DatasetManifestEntry> datasets)
    {
        if (manifest.SchemaVersion != RunManifest.CurrentSchemaVersion
            || manifest.Competence != options.Competence
            || manifest.SourceUrl != options.SourceUrl
            || manifest.Endpoint != options.Endpoint?.ToString()
            || manifest.FilterFingerprint != filterFingerprint
            || manifest.AcquisitionManifestFingerprint != acquisitionManifestFingerprint)
        {
            throw new SafeEtlException("O manifesto existente não corresponde à configuração desta execução.");
        }

        var existing = manifest.Datasets.OrderBy(DatasetIdentity).ToArray();
        var current = datasets.OrderBy(DatasetIdentity).ToArray();
        if (existing.Length != current.Length
            || existing.Zip(current).Any(pair => DatasetIdentity(pair.First) != DatasetIdentity(pair.Second)))
        {
            throw new SafeEtlException(
                "Os arquivos do snapshot mudaram desde o checkpoint; use outro diretório de estado após validar o snapshot.");
        }
    }

    private static string DatasetIdentity(DatasetManifestEntry entry) =>
        $"{entry.Kind}|{entry.ContainerName}|{entry.EntryName}|{entry.ContainerLength}|"
        + $"{entry.ContentLength}|{entry.ContainerSha256}";

    private async Task SaveManifestAsync(CancellationToken cancellationToken)
    {
        var temporaryPath = _manifestPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var stream = new FileStream(
                             temporaryPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             16 * 1024,
                             FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, Manifest, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
            }

            File.Move(temporaryPath, _manifestPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
    }
}
