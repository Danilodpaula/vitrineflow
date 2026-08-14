namespace VitrineFlow.CnpjEtl;

public enum DatasetKind
{
    Empresas,
    Estabelecimentos,
    Cnaes,
    Municipios
}

public sealed record EstablishmentCandidate(
    string Cnpj,
    string CnpjBase,
    string? TradeName,
    string PrimaryCnaeCode,
    string MunicipalityCode,
    string State);

public sealed record CnpjImportPayload(
    string Cnpj,
    string LegalName,
    string? TradeName,
    string PrimaryCnaeCode,
    string PrimaryCnaeDescription,
    string City,
    string State,
    string RegistrationStatusCode,
    DateOnly ObtainedAt,
    string SourceUrl);

public sealed record ResolvedFilters(
    IReadOnlySet<string> States,
    IReadOnlySet<string> MunicipalityCodes,
    IReadOnlySet<string> CnaeCodes);

public sealed class EtlCounters
{
    public long CnaeRowsRead { get; set; }

    public long MunicipalityRowsRead { get; set; }

    public long EstablishmentRowsRead { get; set; }

    public long ActiveRows { get; set; }

    public long FilteredRows { get; set; }

    public long InvalidRows { get; set; }

    public long AlreadyCompleted { get; set; }

    public long CandidatesSelected { get; set; }

    public long CompanyRowsRead { get; set; }

    public long Imported { get; set; }

    public long DryRunRecords { get; set; }

    public bool BatchLimitReached { get; set; }
}

public sealed record DatasetManifestEntry(
    DatasetKind Kind,
    string ContainerName,
    string? EntryName,
    long ContainerLength,
    long ContentLength,
    DateTimeOffset LastWriteUtc,
    string ContainerSha256);

public sealed class RunManifest
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public required string Competence { get; init; }

    public required string SourceUrl { get; init; }

    public string? Endpoint { get; init; }

    public required string FilterFingerprint { get; init; }

    public required string AcquisitionManifestFingerprint { get; init; }

    public required DateOnly ObtainedAt { get; init; }

    public required IReadOnlyList<DatasetManifestEntry> Datasets { get; init; }

    public required string Status { get; set; }

    public required bool DryRun { get; set; }

    public required DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset? FinishedAtUtc { get; set; }

    public EtlCounters Counters { get; set; } = new();
}
