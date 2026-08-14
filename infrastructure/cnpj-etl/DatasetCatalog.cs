using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace VitrineFlow.CnpjEtl;

public sealed class DatasetCatalog
{
    private readonly IReadOnlyList<DatasetPart> _parts;

    private DatasetCatalog(IReadOnlyList<DatasetPart> parts, int ignoredFiles)
    {
        _parts = parts;
        IgnoredFiles = ignoredFiles;
    }

    public int IgnoredFiles { get; }

    public IReadOnlyList<DatasetPart> this[DatasetKind kind] =>
        _parts.Where(part => part.Kind == kind).ToArray();

    public IReadOnlyList<DatasetManifestEntry> ManifestEntries =>
        _parts.Select(part => part.ManifestEntry).ToArray();

    public static DatasetCatalog Discover(VerifiedAcquisitionManifest acquisition)
    {
        var parts = new List<DatasetPart>();
        var verifiedNames = acquisition.Files.Select(file => file.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ignoredFiles = Directory.EnumerateFiles(
                acquisition.SnapshotDirectory,
                "*",
                SearchOption.TopDirectoryOnly)
            .Count(path =>
            {
                var extension = Path.GetExtension(path);
                return (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
                    && !verifiedNames.Contains(Path.GetFileName(path));
            });
        foreach (var verifiedFile in acquisition.Files.OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase))
        {
            var extension = Path.GetExtension(verifiedFile.Name);
            if (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(DatasetPart.FromCsv(verifiedFile));
                continue;
            }

            try
            {
                using var archive = ZipFile.OpenRead(verifiedFile.Path);
                var matchingEntries = archive.Entries
                    .Where(entry => entry.Length > 0 && ClassifyName(entry.Name) == verifiedFile.Kind)
                    .OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (matchingEntries.Length == 0)
                {
                    throw new SafeEtlException("Um ZIP selecionado não contém o CSV do tipo declarado.");
                }

                parts.AddRange(matchingEntries.Select(entry => DatasetPart.FromZip(verifiedFile, entry)));
            }
            catch (InvalidDataException exception)
            {
                throw new SafeEtlException("Um ZIP selecionado está inválido ou corrompido.", exception);
            }
        }

        var missingKinds = Enum.GetValues<DatasetKind>()
            .Where(kind => parts.All(part => part.Kind != kind))
            .ToArray();
        if (missingKinds.Length > 0)
        {
            throw new SafeEtlException(
                $"O snapshot não contém todos os conjuntos obrigatórios: {string.Join(", ", missingKinds)}.");
        }

        return new DatasetCatalog(
            parts.OrderBy(part => part.Kind)
                .ThenBy(part => part.ContainerName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(part => part.EntryName, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            ignoredFiles);
    }

    public static DatasetKind? ClassifyName(string name)
    {
        var normalized = RemoveDiacritics(name).ToUpperInvariant();
        if (normalized.Contains("SOCIO", StringComparison.Ordinal))
        {
            return null;
        }

        if (normalized.Contains("ESTABELE", StringComparison.Ordinal))
        {
            return DatasetKind.Estabelecimentos;
        }

        if (normalized.Contains("EMPRESA", StringComparison.Ordinal)
            || normalized.Contains("EMPRECSV", StringComparison.Ordinal))
        {
            return DatasetKind.Empresas;
        }

        if (normalized.Contains("CNAE", StringComparison.Ordinal))
        {
            return DatasetKind.Cnaes;
        }

        if (normalized.Contains("MUNIC", StringComparison.Ordinal))
        {
            return DatasetKind.Municipios;
        }

        return null;
    }

    internal static string RemoveDiacritics(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}

public sealed class DatasetPart
{
    private DatasetPart(
        DatasetKind kind,
        string path,
        string containerName,
        string? entryName,
        long containerLength,
        long contentLength,
        DateTimeOffset lastWriteUtc,
        string containerSha256)
    {
        Kind = kind;
        Path = path;
        ContainerName = containerName;
        EntryName = entryName;
        ManifestEntry = new DatasetManifestEntry(
            kind,
            containerName,
            entryName,
            containerLength,
            contentLength,
            lastWriteUtc,
            containerSha256);
    }

    public DatasetKind Kind { get; }

    public string Path { get; }

    public string ContainerName { get; }

    public string? EntryName { get; }

    public DatasetManifestEntry ManifestEntry { get; }

    public static DatasetPart FromCsv(VerifiedAcquisitionFile file) =>
        new(
            file.Kind,
            file.Path,
            file.Name,
            null,
            file.Length,
            file.Length,
            file.LastWriteUtc,
            file.Sha256);

    public static DatasetPart FromZip(VerifiedAcquisitionFile file, ZipArchiveEntry entry) =>
        new(
            file.Kind,
            file.Path,
            file.Name,
            entry.FullName,
            file.Length,
            entry.Length,
            file.LastWriteUtc,
            file.Sha256);

    public TextReaderLease OpenTextReader()
    {
        if (EntryName is null)
        {
            var stream = new FileStream(
                Path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                1024 * 1024,
                FileOptions.SequentialScan);
            var reader = new StreamReader(stream, Encoding.Latin1, true, 1024 * 1024, leaveOpen: false);
            return new TextReaderLease(reader);
        }

        var archiveStream = new FileStream(
            Path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            1024 * 1024,
            FileOptions.SequentialScan);
        try
        {
            var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);
            var entry = archive.GetEntry(EntryName)
                ?? throw new SafeEtlException("O conteúdo de um ZIP mudou após a descoberta do snapshot.");
            var entryStream = entry.Open();
            var reader = new StreamReader(entryStream, Encoding.Latin1, true, 1024 * 1024, leaveOpen: false);
            return new TextReaderLease(reader, archive);
        }
        catch
        {
            archiveStream.Dispose();
            throw;
        }
    }
}

public sealed class TextReaderLease : IDisposable
{
    private readonly IDisposable? _owner;

    public TextReaderLease(TextReader reader, IDisposable? owner = null)
    {
        Reader = reader;
        _owner = owner;
    }

    public TextReader Reader { get; }

    public void Dispose()
    {
        Reader.Dispose();
        _owner?.Dispose();
    }
}
