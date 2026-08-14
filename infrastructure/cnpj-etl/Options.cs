using System.Globalization;
using System.Net;
using System.Text;

namespace VitrineFlow.CnpjEtl;

public sealed record EtlOptions(
    string SnapshotDirectory,
    string AcquisitionManifestPath,
    string StateDirectory,
    string Competence,
    string SourceUrl,
    IReadOnlySet<string> StateAllowlist,
    IReadOnlySet<string> MunicipalityAllowlist,
    IReadOnlySet<string> CnaeAllowlist,
    Uri? Endpoint,
    string CnpjImportKeyEnvironmentVariable,
    DateOnly? ObtainedAt,
    int MaxRecords,
    double RequestsPerSecond,
    int MaxAttempts,
    TimeSpan RequestTimeout,
    TimeSpan InitialBackoff,
    TimeSpan MaximumBackoff,
    int ProgressEvery,
    bool DryRun);

public static class CommandLineOptions
{
    private const string DefaultKeyEnvironmentVariable = "VITRINEFLOW_CNPJ_IMPORT_API_KEY";

    public static bool IsHelpRequested(string[] args) =>
        args.Length == 0 || args.Any(argument => argument is "--help" or "-h");

    public static EtlOptions Parse(string[] args, DateOnly today)
    {
        var values = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var valueOptions = new HashSet<string>(StringComparer.Ordinal)
        {
            "--snapshot-dir",
            "--acquisition-manifest",
            "--state-dir",
            "--competence",
            "--source-url",
            "--ufs",
            "--municipalities",
            "--municipality-file",
            "--cnaes",
            "--cnae-file",
            "--endpoint",
            "--cnpj-import-key-env",
            "--obtained-at",
            "--max-records",
            "--requests-per-second",
            "--max-attempts",
            "--request-timeout-seconds",
            "--initial-backoff-seconds",
            "--max-backoff-seconds",
            "--progress-every"
        };

        for (var index = 0; index < args.Length; index++)
        {
            var rawArgument = args[index];
            var equalsIndex = rawArgument.IndexOf('=');
            var option = equalsIndex > 0 ? rawArgument[..equalsIndex] : rawArgument;

            if (option is "--dry-run")
            {
                if (equalsIndex >= 0)
                {
                    throw new SafeEtlException("A opção --dry-run não recebe valor.");
                }

                flags.Add(option);
                continue;
            }

            if (!valueOptions.Contains(option))
            {
                throw new SafeEtlException($"Opção desconhecida: {option}.");
            }

            string value;
            if (equalsIndex > 0)
            {
                value = rawArgument[(equalsIndex + 1)..];
            }
            else
            {
                if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new SafeEtlException($"A opção {option} exige um valor.");
                }

                value = args[index];
            }

            if (!values.TryGetValue(option, out var optionValues))
            {
                optionValues = new List<string>();
                values[option] = optionValues;
            }

            optionValues.Add(value);
        }

        var snapshotDirectory = Path.GetFullPath(RequiredSingle(values, "--snapshot-dir"));
        if (!Directory.Exists(snapshotDirectory))
        {
            throw new SafeEtlException("O diretório do snapshot não existe.");
        }

        var acquisitionManifestPath = Path.GetFullPath(
            RequiredSingle(values, "--acquisition-manifest"));
        if (!File.Exists(acquisitionManifestPath))
        {
            throw new SafeEtlException("O manifesto de aquisição não existe.");
        }

        var competence = RequiredSingle(values, "--competence");
        var source = OfficialSnapshotSource.Parse(RequiredSingle(values, "--source-url"), competence, today);
        var dryRun = flags.Contains("--dry-run");
        var endpoint = OptionalSingle(values, "--endpoint") is { } endpointValue
            ? ValidateEndpoint(endpointValue)
            : null;
        if (!dryRun && endpoint is null)
        {
            throw new SafeEtlException("A opção --endpoint é obrigatória fora do modo dry-run.");
        }

        var stateDirectory = OptionalSingle(values, "--state-dir") is { } stateValue
            ? Path.GetFullPath(stateValue)
            : Path.Combine(snapshotDirectory, ".vitrineflow-cnpj-etl");
        var states = ReadLists(values, "--ufs", null)
            .Select(value => value.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
        if (states.Count == 0 || states.Any(value => value.Length != 2 || !value.All(char.IsAsciiLetter)))
        {
            throw new SafeEtlException("--ufs deve conter uma allowlist de UFs com duas letras.");
        }

        var municipalities = ReadLists(values, "--municipalities", "--municipality-file")
            .Select(value => value.Trim())
            .Where(value => value.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (municipalities.Count == 0)
        {
            throw new SafeEtlException("Informe ao menos um município em --municipalities ou --municipality-file.");
        }

        var cnaes = ReadLists(values, "--cnaes", "--cnae-file")
            .Select(NormalizeCnae)
            .ToHashSet(StringComparer.Ordinal);
        if (cnaes.Count == 0 || cnaes.Any(value => value.Length != 7 || !value.All(char.IsAsciiDigit)))
        {
            throw new SafeEtlException("A allowlist de CNAEs deve conter códigos válidos de sete dígitos.");
        }

        var obtainedAt = ParseOptionalDate(values, "--obtained-at");
        var firstDayOfCompetence = DateOnly.ParseExact(
            $"{competence}-01",
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture);
        if (obtainedAt is not null && (obtainedAt < firstDayOfCompetence || obtainedAt > today))
        {
            throw new SafeEtlException("--obtained-at deve estar entre o início da competência e a data atual.");
        }

        var maxRecords = ParseInt(values, "--max-records", 1_000, 1, 1_000_000);
        var requestsPerSecond = ParseDouble(values, "--requests-per-second", 2, 0.01, 100);
        var maxAttempts = ParseInt(values, "--max-attempts", 5, 1, 10);
        var requestTimeoutSeconds = ParseDouble(values, "--request-timeout-seconds", 30, 1, 300);
        var initialBackoffSeconds = ParseDouble(values, "--initial-backoff-seconds", 1, 0.1, 60);
        var maximumBackoffSeconds = ParseDouble(values, "--max-backoff-seconds", 30, 0.1, 300);
        if (maximumBackoffSeconds < initialBackoffSeconds)
        {
            throw new SafeEtlException("--max-backoff-seconds não pode ser menor que --initial-backoff-seconds.");
        }

        var progressEvery = ParseInt(values, "--progress-every", 100_000, 1, 10_000_000);
        var keyEnvironmentVariable = OptionalSingle(values, "--cnpj-import-key-env")
            ?? DefaultKeyEnvironmentVariable;
        if (string.IsNullOrWhiteSpace(keyEnvironmentVariable)
            || keyEnvironmentVariable.Any(character => !(char.IsAsciiLetterOrDigit(character) || character == '_')))
        {
            throw new SafeEtlException("O nome informado em --cnpj-import-key-env é inválido.");
        }

        return new EtlOptions(
            snapshotDirectory,
            acquisitionManifestPath,
            stateDirectory,
            competence,
            source.CanonicalUrl,
            states,
            municipalities,
            cnaes,
            endpoint,
            keyEnvironmentVariable,
            obtainedAt,
            maxRecords,
            requestsPerSecond,
            maxAttempts,
            TimeSpan.FromSeconds(requestTimeoutSeconds),
            TimeSpan.FromSeconds(initialBackoffSeconds),
            TimeSpan.FromSeconds(maximumBackoffSeconds),
            progressEvery,
            dryRun);
    }

    public static string HelpText =>
        """
        ETL mensal dos Dados Abertos do CNPJ para o VitrineFlow

        Uso:
          dotnet run --project VitrineFlow.CnpjEtl.csproj -- [opções]

        Obrigatórias:
          --snapshot-dir PATH             diretório local do snapshot mensal
          --acquisition-manifest PATH     manifesto da aquisição com SHA-256 por arquivo
          --competence AAAA-MM            competência oficial
          --source-url URL                URL HTTPS oficial da competência
          --ufs AM,PA                     allowlist de UFs
          --municipalities Manaus,Parintins  códigos ou nomes permitidos
          --cnaes 4321500,4520001         CNAEs principais permitidos
          --endpoint URL                  .../sources/cnpj/import (dispensado em dry-run)

        Allowlists também podem vir de arquivos, uma entrada por linha:
          --municipality-file PATH        pode ser repetida
          --cnae-file PATH                pode ser repetida

        Segurança, checkpoint e limites:
          --cnpj-import-key-env NOME      padrão: VITRINEFLOW_CNPJ_IMPORT_API_KEY
          --state-dir PATH                padrão: SNAPSHOT/.vitrineflow-cnpj-etl
          --obtained-at AAAA-MM-DD        padrão: hoje UTC; preservado no manifesto
          --max-records N                 lote por execução; padrão: 1000
          --requests-per-second N         padrão: 2
          --max-attempts N                padrão: 5
          --request-timeout-seconds N     padrão: 30
          --initial-backoff-seconds N     padrão: 1
          --max-backoff-seconds N         padrão: 30
          --progress-every N              padrão: 100000 linhas
          --dry-run                       filtra e valida sem chamar a API
          --help                          mostra esta ajuda

        A chave é aceita somente por variável de ambiente e nunca por argumento.
        """;

    private static string RequiredSingle(Dictionary<string, List<string>> values, string option) =>
        OptionalSingle(values, option)
        ?? throw new SafeEtlException($"A opção {option} é obrigatória.");

    private static string? OptionalSingle(Dictionary<string, List<string>> values, string option)
    {
        if (!values.TryGetValue(option, out var optionValues))
        {
            return null;
        }

        if (optionValues.Count != 1 || string.IsNullOrWhiteSpace(optionValues[0]))
        {
            throw new SafeEtlException($"A opção {option} deve ser informada uma única vez.");
        }

        return optionValues[0].Trim();
    }

    private static IEnumerable<string> ReadLists(
        Dictionary<string, List<string>> values,
        string inlineOption,
        string? fileOption)
    {
        if (values.TryGetValue(inlineOption, out var inlineValues))
        {
            foreach (var value in inlineValues.SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)))
            {
                if (value.Length > 0)
                {
                    yield return value;
                }
            }
        }

        if (fileOption is null || !values.TryGetValue(fileOption, out var files))
        {
            yield break;
        }

        foreach (var file in files)
        {
            var path = Path.GetFullPath(file);
            if (!File.Exists(path))
            {
                throw new SafeEtlException($"Arquivo de allowlist não encontrado para {fileOption}.");
            }

            foreach (var line in File.ReadLines(path, Encoding.UTF8))
            {
                var value = line.Trim();
                if (value.Length > 0 && !value.StartsWith('#'))
                {
                    yield return value;
                }
            }
        }
    }

    private static string NormalizeCnae(string value) =>
        new(value.Where(character => character is not ('.' or '-' or '/') && !char.IsWhiteSpace(character)).ToArray());

    private static DateOnly? ParseOptionalDate(Dictionary<string, List<string>> values, string option)
    {
        var value = OptionalSingle(values, option);
        if (value is null)
        {
            return null;
        }

        if (!DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            throw new SafeEtlException($"{option} deve usar o formato AAAA-MM-DD.");
        }

        return date;
    }

    private static int ParseInt(
        Dictionary<string, List<string>> values,
        string option,
        int defaultValue,
        int minimum,
        int maximum)
    {
        var value = OptionalSingle(values, option);
        if (value is null)
        {
            return defaultValue;
        }

        if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            || parsed < minimum
            || parsed > maximum)
        {
            throw new SafeEtlException($"{option} deve estar entre {minimum} e {maximum}.");
        }

        return parsed;
    }

    private static double ParseDouble(
        Dictionary<string, List<string>> values,
        string option,
        double defaultValue,
        double minimum,
        double maximum)
    {
        var value = OptionalSingle(values, option);
        if (value is null)
        {
            return defaultValue;
        }

        if (!double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed)
            || !double.IsFinite(parsed)
            || parsed < minimum
            || parsed > maximum)
        {
            throw new SafeEtlException($"{option} deve estar entre {minimum} e {maximum}.");
        }

        return parsed;
    }

    private static Uri ValidateEndpoint(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var endpoint)
            || !string.IsNullOrEmpty(endpoint.UserInfo)
            || !string.IsNullOrEmpty(endpoint.Query)
            || !string.IsNullOrEmpty(endpoint.Fragment)
            || !string.Equals(endpoint.AbsolutePath.TrimEnd('/'), "/sources/cnpj/import", StringComparison.Ordinal))
        {
            throw new SafeEtlException("--endpoint deve apontar exatamente para /sources/cnpj/import.");
        }

        var isHttps = endpoint.Scheme == Uri.UriSchemeHttps;
        var isLocalHttp = endpoint.Scheme == Uri.UriSchemeHttp
            && (string.Equals(endpoint.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || IPAddress.TryParse(endpoint.Host, out var address) && IPAddress.IsLoopback(address));
        if (!isHttps && !isLocalHttp)
        {
            throw new SafeEtlException("--endpoint exige HTTPS, exceto para loopback local.");
        }

        return endpoint;
    }
}

public sealed record OfficialSnapshotSource(string Competence, string CanonicalUrl)
{
    private const string OfficialHost = "arquivos.receitafederal.gov.br";

    private static readonly string[] Prefixes =
    {
        "/dados/cnpj/dados_abertos_cnpj/",
        "/cnpj/dados_abertos_cnpj/"
    };

    public static OfficialSnapshotSource Parse(string value, string expectedCompetence, DateOnly today)
    {
        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, OfficialHost, StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.AbsolutePath.Contains('%'))
        {
            throw new SafeEtlException("A URL do snapshot deve usar o host HTTPS oficial da Receita Federal.");
        }

        var prefix = Prefixes.FirstOrDefault(candidate =>
            uri.AbsolutePath.StartsWith(candidate, StringComparison.Ordinal));
        if (prefix is null)
        {
            throw new SafeEtlException("A URL não aponta para o repositório oficial dos Dados Abertos do CNPJ.");
        }

        var competence = uri.AbsolutePath[prefix.Length..].Trim('/');
        if (competence.Contains('/')
            || !DateOnly.TryParseExact(
                $"{competence}-01",
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var competenceDate))
        {
            throw new SafeEtlException("A URL deve apontar para a raiz de uma competência mensal AAAA-MM.");
        }

        if (!string.Equals(competence, expectedCompetence, StringComparison.Ordinal))
        {
            throw new SafeEtlException("A competência da URL não corresponde a --competence.");
        }

        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        if (competenceDate > currentMonth)
        {
            throw new SafeEtlException("A competência não pode estar no futuro.");
        }

        return new OfficialSnapshotSource(
            competence,
            $"https://{OfficialHost}{prefix}{competence}/");
    }
}
