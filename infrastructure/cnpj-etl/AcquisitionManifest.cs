using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace VitrineFlow.CnpjEtl;

public sealed record VerifiedAcquisitionFile(
    DatasetKind Kind,
    string Name,
    string Path,
    long Length,
    DateTimeOffset LastWriteUtc,
    string Sha256);

public sealed record VerifiedAcquisitionManifest(
    string SnapshotDirectory,
    string Competence,
    string SourceUrl,
    string Fingerprint,
    IReadOnlyList<VerifiedAcquisitionFile> Files);

public static class AcquisitionManifest
{
    private const int CurrentSchemaVersion = 1;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static async Task<VerifiedAcquisitionManifest> LoadAndVerifyAsync(
        string manifestPath,
        string snapshotDirectory,
        string competence,
        string sourceUrl,
        CancellationToken cancellationToken)
    {
        AcquisitionManifestDocument document;
        try
        {
            await using var stream = new FileStream(
                manifestPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                16 * 1024,
                FileOptions.SequentialScan);
            document = await JsonSerializer.DeserializeAsync<AcquisitionManifestDocument>(
                    stream,
                    JsonOptions,
                    cancellationToken)
                ?? throw new SafeEtlException("O manifesto de aquisição está vazio.");
        }
        catch (JsonException exception)
        {
            throw new SafeEtlException("O manifesto de aquisição contém JSON inválido.", exception);
        }
        catch (IOException exception)
        {
            throw new SafeEtlException("Não foi possível ler o manifesto de aquisição.", exception);
        }
        catch (UnauthorizedAccessException exception)
        {
            throw new SafeEtlException("Não foi possível ler o manifesto de aquisição.", exception);
        }

        if (document.SchemaVersion != CurrentSchemaVersion
            || !string.Equals(document.Competence, competence, StringComparison.Ordinal)
            || !string.Equals(document.SourceUrl, sourceUrl, StringComparison.Ordinal))
        {
            throw new SafeEtlException(
                "O manifesto de aquisição não corresponde à versão, URL oficial e competência desta execução.");
        }

        if (document.Files is null || document.Files.Count == 0 || document.Files.Count > 1024)
        {
            throw new SafeEtlException("O manifesto de aquisição deve declarar explicitamente os arquivos do snapshot.");
        }

        var declarations = new List<(AcquisitionFileDocument Document, DatasetKind Kind)>(document.Files.Count);
        var declaredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in document.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Name)
                || file.Name != file.Name.Trim()
                || file.Name.IndexOfAny(['/', '\\', ':']) >= 0
                || file.Name is "." or ".."
                || !declaredNames.Add(file.Name))
            {
                throw new SafeEtlException("O manifesto de aquisição contém nome de arquivo inválido ou duplicado.");
            }

            var extension = System.IO.Path.GetExtension(file.Name);
            var kind = extension is not null
                && (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                    || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                ? DatasetCatalog.ClassifyName(System.IO.Path.GetFileNameWithoutExtension(file.Name))
                : null;
            if (kind is null)
            {
                throw new SafeEtlException(
                    "O manifesto de aquisição pode listar apenas Empresas, Estabelecimentos, Cnaes e Municipios.");
            }

            if (file.Length is null or < 0
                || string.IsNullOrWhiteSpace(file.Sha256)
                || file.Sha256.Length != 64
                || file.Sha256.Any(character => !char.IsAsciiHexDigit(character)))
            {
                throw new SafeEtlException("Cada arquivo do manifesto exige tamanho e SHA-256 válidos.");
            }

            declarations.Add((file, kind.Value));
        }

        var missingKinds = Enum.GetValues<DatasetKind>()
            .Where(kind => declarations.All(file => file.Kind != kind))
            .ToArray();
        if (missingKinds.Length > 0)
        {
            throw new SafeEtlException(
                $"O manifesto não contém todos os conjuntos obrigatórios: {string.Join(", ", missingKinds)}.");
        }

        var onDiskAllowedFiles = Directory.EnumerateFiles(snapshotDirectory, "*", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                var extension = System.IO.Path.GetExtension(path);
                return (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                    && DatasetCatalog.ClassifyName(System.IO.Path.GetFileNameWithoutExtension(path)) is not null;
            })
            .Select(path => System.IO.Path.GetFileName(path)!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!declaredNames.SetEquals(onDiskAllowedFiles))
        {
            throw new SafeEtlException(
                "O conjunto explícito do manifesto difere dos arquivos permitidos presentes no snapshot.");
        }

        var verifiedFiles = new List<VerifiedAcquisitionFile>(declarations.Count);
        foreach (var declaration in declarations.OrderBy(item => item.Document.Name, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = System.IO.Path.Combine(snapshotDirectory, declaration.Document.Name!);
            var info = new FileInfo(path);
            if (!info.Exists
                || (info.Attributes & FileAttributes.ReparsePoint) != 0
                || info.Length != declaration.Document.Length)
            {
                throw new SafeEtlException(
                    "Um arquivo do snapshot está ausente, é um link ou tem tamanho divergente do manifesto.");
            }

            var lengthBeforeHash = info.Length;
            var lastWriteBeforeHash = new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            string actualSha256;
            try
            {
                await using var stream = new FileStream(
                    info.FullName,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    1024 * 1024,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                actualSha256 = Convert.ToHexString(
                        await SHA256.HashDataAsync(stream, cancellationToken))
                    .ToLowerInvariant();
            }
            catch (IOException exception)
            {
                throw new SafeEtlException("Não foi possível verificar um arquivo do snapshot.", exception);
            }
            catch (UnauthorizedAccessException exception)
            {
                throw new SafeEtlException("Não foi possível verificar um arquivo do snapshot.", exception);
            }

            info.Refresh();
            if (!info.Exists
                || info.Length != lengthBeforeHash
                || info.LastWriteTimeUtc != lastWriteBeforeHash.UtcDateTime
                || !CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actualSha256),
                    Convert.FromHexString(declaration.Document.Sha256!)))
            {
                throw new SafeEtlException("O SHA-256 de um arquivo do snapshot diverge do manifesto de aquisição.");
            }

            verifiedFiles.Add(new VerifiedAcquisitionFile(
                declaration.Kind,
                info.Name,
                info.FullName,
                info.Length,
                lastWriteBeforeHash,
                actualSha256));
        }

        return new VerifiedAcquisitionManifest(
            snapshotDirectory,
            competence,
            sourceUrl,
            ComputeFingerprint(competence, sourceUrl, verifiedFiles),
            verifiedFiles);
    }

    private static string ComputeFingerprint(
        string competence,
        string sourceUrl,
        IEnumerable<VerifiedAcquisitionFile> files)
    {
        var builder = new StringBuilder();
        builder.Append(CurrentSchemaVersion).Append('\n')
            .Append(competence).Append('\n')
            .Append(sourceUrl).Append('\n');
        foreach (var file in files.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            builder.Append(file.Name).Append('|')
                .Append(file.Length).Append('|')
                .Append(file.Sha256).Append('\n');
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))
            .ToLowerInvariant();
    }

    private sealed class AcquisitionManifestDocument
    {
        public int? SchemaVersion { get; init; }

        public string? Competence { get; init; }

        public string? SourceUrl { get; init; }

        public IReadOnlyList<AcquisitionFileDocument>? Files { get; init; }
    }

    private sealed class AcquisitionFileDocument
    {
        public string? Name { get; init; }

        public long? Length { get; init; }

        public string? Sha256 { get; init; }
    }
}
