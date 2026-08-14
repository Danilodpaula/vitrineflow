namespace VitrineFlow.CnpjEtl;

public sealed class CnpjEtlRunner
{
    private static readonly int[] EstablishmentFields = [0, 1, 2, 4, 5, 11, 19, 20];
    private readonly IEtlLog _log;

    public CnpjEtlRunner(IEtlLog log)
    {
        _log = log;
    }

    public async Task<EtlCounters> RunAsync(
        EtlOptions options,
        IRecordImporter? importer,
        DateOnly today,
        CancellationToken cancellationToken)
    {
        if (!options.DryRun && importer is null)
        {
            throw new ArgumentNullException(nameof(importer));
        }

        _log.Information("Verificando manifesto de aquisição e SHA-256 de todo o snapshot.");
        var acquisition = await AcquisitionManifest.LoadAndVerifyAsync(
            options.AcquisitionManifestPath,
            options.SnapshotDirectory,
            options.Competence,
            options.SourceUrl,
            cancellationToken);
        _log.Information("Descobrindo os quatro conjuntos permitidos no snapshot verificado.");
        var catalog = DatasetCatalog.Discover(acquisition);
        _log.Information(
            $"Catálogo validado; arquivos ZIP/CSV fora da allowlist ignorados: {catalog.IgnoredFiles:N0}.");

        var counters = new EtlCounters();
        var referenceData = ReferenceDataLoader.Load(catalog, counters, cancellationToken);
        var filters = ReferenceDataLoader.ResolveFilters(options, referenceData);
        var fingerprint = ReferenceDataLoader.ComputeFilterFingerprint(options, filters);

        using var checkpoint = await CheckpointStore.OpenAsync(
            options,
            fingerprint,
            acquisition.Fingerprint,
            catalog.ManifestEntries,
            today,
            cancellationToken);
        try
        {
            var candidates = ScanEstablishments(
                catalog,
                filters,
                checkpoint,
                options,
                counters,
                cancellationToken);
            var legalNames = LoadSelectedLegalNames(catalog, candidates, counters, cancellationToken);
            var missingNames = candidates.Select(candidate => candidate.CnpjBase)
                .Distinct(StringComparer.Ordinal)
                .Count(cnpjBase => !legalNames.ContainsKey(cnpjBase));
            if (missingNames > 0)
            {
                throw new SafeEtlException(
                    $"Empresas não contém a razão social de {missingNames} base(s) selecionada(s).");
            }

            if (options.DryRun)
            {
                counters.DryRunRecords = candidates.Count;
            }
            else
            {
                foreach (var candidate in candidates)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var payload = new CnpjImportPayload(
                        candidate.Cnpj,
                        legalNames[candidate.CnpjBase],
                        candidate.TradeName,
                        candidate.PrimaryCnaeCode,
                        referenceData.Cnaes[candidate.PrimaryCnaeCode],
                        referenceData.Municipalities[candidate.MunicipalityCode],
                        candidate.State,
                        "02",
                        checkpoint.Manifest.ObtainedAt,
                        options.SourceUrl);
                    await importer!.ImportAsync(payload, cancellationToken);
                    checkpoint.MarkCompleted(candidate.Cnpj);
                    counters.Imported++;

                    if (counters.Imported % Math.Min(options.ProgressEvery, 1000) == 0)
                    {
                        _log.Progress("Importação", counters.Imported, counters.Imported);
                    }
                }
            }

            var status = options.DryRun
                ? "dry-run-complete"
                : counters.BatchLimitReached ? "batch-complete" : "complete";
            await checkpoint.FinishAsync(status, counters, CancellationToken.None);
            _log.Summary(counters, options.DryRun);
            return counters;
        }
        catch (OperationCanceledException)
        {
            await checkpoint.FinishAsync("cancelled", counters, CancellationToken.None);
            throw;
        }
        catch
        {
            await checkpoint.FinishAsync("failed", counters, CancellationToken.None);
            throw;
        }
    }

    private List<EstablishmentCandidate> ScanEstablishments(
        DatasetCatalog catalog,
        ResolvedFilters filters,
        CheckpointStore checkpoint,
        EtlOptions options,
        EtlCounters counters,
        CancellationToken cancellationToken)
    {
        _log.Information("Varrendo Estabelecimentos em streaming e aplicando os filtros.");
        var candidates = new List<EstablishmentCandidate>(Math.Min(options.MaxRecords, 100_000));
        var pendingHashes = new HashSet<string>(StringComparer.Ordinal);
        var stop = false;
        foreach (var part in catalog[DatasetKind.Estabelecimentos])
        {
            using var lease = part.OpenTextReader();
            string? line;
            while ((line = lease.Reader.ReadLine()) is not null)
            {
                counters.EstablishmentRowsRead++;
                if (counters.EstablishmentRowsRead % options.ProgressEvery == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _log.Progress(
                        "Estabelecimentos",
                        counters.EstablishmentRowsRead,
                        counters.CandidatesSelected);
                }

                var fields = CsvRowParser.SelectFields(line, EstablishmentFields);
                if (fields.Any(field => field is null))
                {
                    counters.InvalidRows++;
                    continue;
                }

                var status = fields[4]!.Trim();
                if (status != "02")
                {
                    continue;
                }

                counters.ActiveRows++;
                var primaryCnae = fields[5]!.Trim();
                var state = fields[6]!.Trim().ToUpperInvariant();
                var municipalityCode = fields[7]!.Trim();
                if (!filters.States.Contains(state)
                    || !filters.MunicipalityCodes.Contains(municipalityCode)
                    || !filters.CnaeCodes.Contains(primaryCnae))
                {
                    continue;
                }

                counters.FilteredRows++;
                var cnpjBase = Cnpj.Normalize(fields[0]);
                var order = Cnpj.Normalize(fields[1]);
                var digits = Cnpj.Normalize(fields[2]);
                var cnpj = cnpjBase + order + digits;
                if (cnpjBase.Length != 8
                    || order.Length != 4
                    || digits.Length != 2
                    || !Cnpj.IsValid(cnpj))
                {
                    counters.InvalidRows++;
                    continue;
                }

                if (checkpoint.IsCompleted(cnpj))
                {
                    counters.AlreadyCompleted++;
                    continue;
                }

                var hash = CheckpointStore.ComputeIdentifierHash(cnpj);
                if (!pendingHashes.Add(hash))
                {
                    continue;
                }

                var tradeName = fields[3]!.Trim();
                candidates.Add(new EstablishmentCandidate(
                    cnpj,
                    cnpjBase,
                    tradeName.Length == 0 ? null : tradeName,
                    primaryCnae,
                    municipalityCode,
                    state));
                counters.CandidatesSelected++;
                if (candidates.Count >= options.MaxRecords)
                {
                    counters.BatchLimitReached = true;
                    stop = true;
                    break;
                }
            }

            if (stop)
            {
                break;
            }

            cancellationToken.ThrowIfCancellationRequested();
        }

        return candidates;
    }

    private static Dictionary<string, string> LoadSelectedLegalNames(
        DatasetCatalog catalog,
        IReadOnlyCollection<EstablishmentCandidate> candidates,
        EtlCounters counters,
        CancellationToken cancellationToken)
    {
        var remaining = candidates.Select(candidate => candidate.CnpjBase)
            .ToHashSet(StringComparer.Ordinal);
        var legalNames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (remaining.Count == 0)
        {
            return legalNames;
        }

        foreach (var part in catalog[DatasetKind.Empresas])
        {
            using var lease = part.OpenTextReader();
            string? line;
            while ((line = lease.Reader.ReadLine()) is not null)
            {
                counters.CompanyRowsRead++;
                if ((counters.CompanyRowsRead & 0xFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var fields = CsvRowParser.SelectFields(line, 0, 1);
                var cnpjBase = Cnpj.Normalize(fields[0]);
                if (!remaining.Contains(cnpjBase))
                {
                    continue;
                }

                var legalName = fields[1]?.Trim();
                if (string.IsNullOrWhiteSpace(legalName))
                {
                    continue;
                }

                legalNames[cnpjBase] = legalName;
                remaining.Remove(cnpjBase);
                if (remaining.Count == 0)
                {
                    return legalNames;
                }
            }
        }

        return legalNames;
    }
}
