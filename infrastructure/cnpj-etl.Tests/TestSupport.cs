using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitrineFlow.CnpjEtl;

namespace VitrineFlow.CnpjEtl.Tests;

internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vitrineflow-cnpj-etl-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}

internal static class SyntheticSnapshot
{
    private static readonly Encoding Latin1 = Encoding.Latin1;

    public static void Write(string directory)
    {
        WriteLines(
            System.IO.Path.Combine(directory, "Cnaes.csv"),
            Csv("4321500", "Instalação e manutenção elétrica"),
            Csv("9999999", "Outro CNAE"));
        WriteLines(
            System.IO.Path.Combine(directory, "Municipios.csv"),
            Csv("0255", "MANAUS"),
            Csv("0001", "OUTRA CIDADE"));
        WriteLines(
            System.IO.Path.Combine(directory, "Empresas0.csv"),
            Csv("12ABC345", "EMPRESA SINTÉTICA LTDA"),
            Csv("12345678", "OUTRA EMPRESA"));
        WriteLines(
            System.IO.Path.Combine(directory, "Estabelecimentos0.csv"),
            Establishment("12ABC345", "01DE", "35", "Empresa sintética", "02", "4321500", "AM", "0255"),
            Establishment("12345678", "0001", "95", "Inativa", "08", "4321500", "AM", "0255"),
            Establishment("12345678", "0001", "95", "CNAE fora", "02", "9999999", "AM", "0255"),
            Establishment("12345678", "0001", "95", "Município fora", "02", "4321500", "AM", "0001"));
        File.WriteAllText(System.IO.Path.Combine(directory, "Socios0.csv"), "DADO PROIBIDO", Latin1);
        WriteAcquisitionManifest(directory);
    }

    public static void WriteEmptyRequiredCsvFiles(string directory, bool includeEmpresas = true)
    {
        if (includeEmpresas)
        {
            File.WriteAllText(System.IO.Path.Combine(directory, "Empresas0.csv"), string.Empty, Latin1);
        }

        File.WriteAllText(System.IO.Path.Combine(directory, "Estabelecimentos0.csv"), string.Empty, Latin1);
        File.WriteAllText(System.IO.Path.Combine(directory, "Cnaes.csv"), string.Empty, Latin1);
        File.WriteAllText(System.IO.Path.Combine(directory, "Municipios.csv"), string.Empty, Latin1);
        WriteAcquisitionManifest(directory);
    }

    public static EtlOptions Options(string directory, bool dryRun) => new(
        directory,
        System.IO.Path.Combine(directory, "acquisition-manifest.json"),
        System.IO.Path.Combine(directory, "state"),
        "2026-07",
        "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
        new HashSet<string>(["AM"], StringComparer.Ordinal),
        new HashSet<string>(["MANAUS"], StringComparer.OrdinalIgnoreCase),
        new HashSet<string>(["4321500"], StringComparer.Ordinal),
        dryRun ? null : new Uri("https://api.example.test/sources/cnpj/import"),
        "TEST_KEY",
        new DateOnly(2026, 7, 1),
        10,
        100,
        3,
        TimeSpan.FromSeconds(2),
        TimeSpan.Zero,
        TimeSpan.Zero,
        100,
        dryRun);

    public static string WriteAcquisitionManifest(
        string directory,
        string? competence = null,
        string? sourceUrl = null)
    {
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                var extension = System.IO.Path.GetExtension(path);
                return (extension.Equals(".csv", StringComparison.OrdinalIgnoreCase)
                        || extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                    && DatasetCatalog.ClassifyName(
                        System.IO.Path.GetFileNameWithoutExtension(path)) is not null;
            })
            .OrderBy(System.IO.Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(path => new
            {
                name = System.IO.Path.GetFileName(path),
                length = new FileInfo(path).Length,
                sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant()
            })
            .ToArray();
        var manifest = new
        {
            schemaVersion = 1,
            competence = competence ?? "2026-07",
            sourceUrl = sourceUrl
                ?? "https://arquivos.receitafederal.gov.br/dados/cnpj/dados_abertos_cnpj/2026-07/",
            files
        };
        var path = System.IO.Path.Combine(directory, "acquisition-manifest.json");
        File.WriteAllText(path, JsonSerializer.Serialize(manifest), Encoding.UTF8);
        return path;
    }

    private static string Establishment(
        string cnpjBase,
        string order,
        string digits,
        string tradeName,
        string status,
        string cnae,
        string state,
        string municipality)
    {
        var fields = Enumerable.Repeat(string.Empty, 30).ToArray();
        fields[0] = cnpjBase;
        fields[1] = order;
        fields[2] = digits;
        fields[3] = "1";
        fields[4] = tradeName;
        fields[5] = status;
        fields[11] = cnae;
        fields[19] = state;
        fields[20] = municipality;
        fields[21] = "DADO NÃO SELECIONADO";
        fields[27] = "DADO NÃO SELECIONADO";
        return string.Join(';', fields.Select(Quote));
    }

    private static string Csv(params string[] fields) => string.Join(';', fields.Select(Quote));

    private static string Quote(string value) => $"\"{value.Replace("\"", "\"\"")}\"";

    private static void WriteLines(string path, params string[] lines) =>
        File.WriteAllLines(path, lines, Latin1);
}
