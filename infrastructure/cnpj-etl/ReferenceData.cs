using System.Security.Cryptography;
using System.Text;

namespace VitrineFlow.CnpjEtl;

public sealed record ReferenceData(
    IReadOnlyDictionary<string, string> Cnaes,
    IReadOnlyDictionary<string, string> Municipalities);

public static class ReferenceDataLoader
{
    public static ReferenceData Load(DatasetCatalog catalog, EtlCounters counters, CancellationToken cancellationToken)
    {
        var cnaes = LoadDictionary(
            catalog[DatasetKind.Cnaes],
            () => counters.CnaeRowsRead++,
            cancellationToken);
        var municipalities = LoadDictionary(
            catalog[DatasetKind.Municipios],
            () => counters.MunicipalityRowsRead++,
            cancellationToken);

        if (cnaes.Count == 0 || municipalities.Count == 0)
        {
            throw new SafeEtlException("Os dicionários CNAE e Municípios não podem estar vazios.");
        }

        return new ReferenceData(cnaes, municipalities);
    }

    public static ResolvedFilters ResolveFilters(EtlOptions options, ReferenceData referenceData)
    {
        var missingCnaes = options.CnaeAllowlist.Count(code => !referenceData.Cnaes.ContainsKey(code));
        if (missingCnaes > 0)
        {
            throw new SafeEtlException($"A allowlist contém {missingCnaes} CNAE(s) ausente(s) do snapshot.");
        }

        var resolvedMunicipalities = new HashSet<string>(StringComparer.Ordinal);
        var unresolvedMunicipalities = 0;
        foreach (var requested in options.MunicipalityAllowlist)
        {
            var trimmed = requested.Trim();
            if (trimmed.All(char.IsAsciiDigit))
            {
                if (referenceData.Municipalities.ContainsKey(trimmed))
                {
                    resolvedMunicipalities.Add(trimmed);
                }
                else
                {
                    unresolvedMunicipalities++;
                }

                continue;
            }

            var normalizedName = NormalizeName(trimmed);
            var matches = referenceData.Municipalities
                .Where(item => NormalizeName(item.Value) == normalizedName)
                .Select(item => item.Key)
                .ToArray();
            if (matches.Length == 0)
            {
                unresolvedMunicipalities++;
            }
            else
            {
                resolvedMunicipalities.UnionWith(matches);
            }
        }

        if (unresolvedMunicipalities > 0)
        {
            throw new SafeEtlException(
                $"A allowlist contém {unresolvedMunicipalities} município(s) ausente(s) do snapshot.");
        }

        return new ResolvedFilters(
            options.StateAllowlist,
            resolvedMunicipalities,
            options.CnaeAllowlist);
    }

    public static string ComputeFilterFingerprint(EtlOptions options, ResolvedFilters filters)
    {
        var canonical = string.Join(
            '\n',
            new[]
            {
                "v1",
                options.Competence,
                options.SourceUrl,
                options.DryRun ? "MODE=DRY-RUN" : $"ENDPOINT={options.Endpoint}",
                "UF=" + string.Join(',', filters.States.Order(StringComparer.Ordinal)),
                "MUNIC=" + string.Join(',', filters.MunicipalityCodes.Order(StringComparer.Ordinal)),
                "CNAE=" + string.Join(',', filters.CnaeCodes.Order(StringComparer.Ordinal))
            });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    public static string NormalizeName(string value) =>
        string.Join(
            ' ',
            DatasetCatalog.RemoveDiacritics(value)
                .ToUpperInvariant()
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static Dictionary<string, string> LoadDictionary(
        IReadOnlyList<DatasetPart> parts,
        Action incrementCounter,
        CancellationToken cancellationToken)
    {
        var dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            using var lease = part.OpenTextReader();
            string? line;
            var lineNumber = 0L;
            while ((line = lease.Reader.ReadLine()) is not null)
            {
                incrementCounter();
                if ((++lineNumber & 0xFFF) == 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                var fields = CsvRowParser.SelectFields(line, 0, 1);
                var code = fields[0]?.Trim();
                var description = fields[1]?.Trim();
                if (string.IsNullOrEmpty(code) || string.IsNullOrWhiteSpace(description))
                {
                    continue;
                }

                if (dictionary.TryGetValue(code, out var existing)
                    && !string.Equals(existing, description, StringComparison.Ordinal))
                {
                    throw new SafeEtlException("Um dicionário do snapshot contém códigos duplicados divergentes.");
                }

                dictionary[code] = description;
            }
        }

        return dictionary;
    }
}
