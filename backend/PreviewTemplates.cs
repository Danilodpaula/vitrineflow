using System.Globalization;
using System.Text;

public sealed record PreviewTemplateDefinition(
    string Key,
    string SegmentLabel,
    string HeroIntroduction,
    IReadOnlyList<string> PlaceholderServices);

public static class PreviewTemplateCatalog
{
    public static IReadOnlyList<PreviewTemplateDefinition> All { get; } =
    [
        new(
            "climatizacao-v1",
            "Climatização e refrigeração",
            "Estrutura demonstrativa para apresentar soluções térmicas, manutenção e atendimento técnico com informações verificáveis.",
            [
                "Instalação e dimensionamento — conteúdo a confirmar",
                "Manutenção preventiva — conteúdo a confirmar",
                "Diagnóstico técnico — conteúdo a confirmar"
            ]),
        new(
            "eletrica-v1",
            "Elétrica e manutenção",
            "Estrutura demonstrativa para organizar serviços elétricos, segurança da instalação e atendimento com informações verificáveis.",
            [
                "Instalações elétricas — conteúdo a confirmar",
                "Manutenção e reparos — conteúdo a confirmar",
                "Inspeção técnica — conteúdo a confirmar"
            ]),
        new(
            "oficina-v1",
            "Oficina mecânica e autoelétrica",
            "Estrutura demonstrativa para explicar diagnóstico, manutenção automotiva e etapas do atendimento com informações verificáveis.",
            [
                "Diagnóstico automotivo — conteúdo a confirmar",
                "Manutenção mecânica — conteúdo a confirmar",
                "Serviços autoelétricos — conteúdo a confirmar"
            ])
    ];

    public static PreviewTemplateDefinition Select(string? segment)
    {
        var normalized = Normalize(segment ?? string.Empty);
        if (normalized.Contains("eletric", StringComparison.Ordinal)
            && !normalized.Contains("autoeletric", StringComparison.Ordinal))
        {
            return All[1];
        }

        if (normalized.Contains("oficina", StringComparison.Ordinal)
            || normalized.Contains("mecanic", StringComparison.Ordinal)
            || normalized.Contains("automot", StringComparison.Ordinal)
            || normalized.Contains("autoeletric", StringComparison.Ordinal))
        {
            return All[2];
        }

        return All[0];
    }

    private static string Normalize(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString();
    }
}
