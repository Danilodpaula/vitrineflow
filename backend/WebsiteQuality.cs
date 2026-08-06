using System.Text.RegularExpressions;

public sealed record WebsiteQualityCheck(
    string Id,
    string Label,
    string Status,
    int Points,
    int MaxPoints,
    string Message);

public sealed record WebsiteQualityAssessment(
    string Status,
    int? Score,
    string MobileStatus,
    IReadOnlyList<WebsiteQualityCheck> Checks)
{
    public static WebsiteQualityAssessment NotChecked { get; } =
        new("not_checked", null, "not_checked", Array.Empty<WebsiteQualityCheck>());
}

public static class WebsiteQualityPolicy
{
    public const int MaximumHtmlBytes = 256 * 1024;

    private static readonly Regex HtmlDocumentPattern = CreatePattern("""<html\b[^>]*>""");
    private static readonly Regex ViewportPattern = CreatePattern("""<meta\b[^>]{0,2048}\bname\s*=\s*['"]?viewport\b[^>]*>""");
    private static readonly Regex TitlePattern = CreatePattern("""<title\b[^>]{0,512}>\s*[^<\s][^<]{0,300}</title\s*>""");
    private static readonly Regex DescriptionPattern = CreatePattern("""<meta\b[^>]{0,2048}\bname\s*=\s*['"]?description\b[^>]*\bcontent\s*=\s*(['"])[^'"]+\1[^>]*>|<meta\b[^>]{0,2048}\bcontent\s*=\s*(['"])[^'"]+\2[^>]*\bname\s*=\s*['"]?description\b[^>]*>""");
    private static readonly Regex LanguagePattern = CreatePattern("""<html\b[^>]{0,2048}\blang\s*=\s*(['"])[^'"\s]+\1[^>]*>""");
    private static readonly Regex PrimaryHeadingPattern = CreatePattern("""<h1\b[^>]*>\s*[^<\s]""");
    private static readonly Regex MainLandmarkPattern = CreatePattern("""<main\b[^>]*>""");

    public static bool IsHtmlMediaType(string? mediaType) =>
        string.Equals(mediaType, "text/html", StringComparison.OrdinalIgnoreCase)
        || string.Equals(mediaType, "application/xhtml+xml", StringComparison.OrdinalIgnoreCase);

    public static WebsiteQualityAssessment Assess(
        Uri finalUri,
        string html,
        int durationMs)
    {
        var checks = new List<WebsiteQualityCheck>
        {
            Check(
                "secure_transport",
                "Conexão HTTPS",
                finalUri.Scheme == Uri.UriSchemeHttps,
                15,
                "A página final usa HTTPS.",
                "A página final não usa HTTPS."),
            Check(
                "html_document",
                "Documento HTML",
                HtmlDocumentPattern.IsMatch(html),
                10,
                "A resposta contém uma estrutura HTML reconhecível.",
                "A estrutura principal do documento HTML não foi identificada."),
            Check(
                "responsive_viewport",
                "Viewport responsivo",
                ViewportPattern.IsMatch(html),
                20,
                "A página declara viewport para dispositivos móveis.",
                "A página não declara um viewport responsivo."),
            Check(
                "page_title",
                "Título da página",
                TitlePattern.IsMatch(html),
                10,
                "A página possui um título preenchido.",
                "A página não possui um título preenchido."),
            Check(
                "meta_description",
                "Descrição",
                DescriptionPattern.IsMatch(html),
                10,
                "A página possui uma descrição básica.",
                "A página não possui meta description preenchida."),
            Check(
                "document_language",
                "Idioma do documento",
                LanguagePattern.IsMatch(html),
                10,
                "O idioma do documento está declarado.",
                "O elemento HTML não declara o idioma da página."),
            Check(
                "primary_heading",
                "Título principal",
                PrimaryHeadingPattern.IsMatch(html),
                10,
                "A página possui um título principal h1.",
                "Nenhum título principal h1 preenchido foi identificado."),
            Check(
                "main_landmark",
                "Região principal",
                MainLandmarkPattern.IsMatch(html),
                5,
                "A página usa a região semântica main.",
                "A região semântica main não foi identificada."),
            PerformanceCheck(durationMs)
        };

        var score = checks.Sum(check => check.Points);
        var status = score switch
        {
            >= 80 => "good",
            >= 55 => "needs_attention",
            _ => "critical"
        };
        var mobileStatus = checks.Single(check => check.Id == "responsive_viewport").Status == "passed"
            ? "ready"
            : "needs_attention";

        return new WebsiteQualityAssessment(status, score, mobileStatus, checks);
    }

    private static WebsiteQualityCheck Check(
        string id,
        string label,
        bool passed,
        int maxPoints,
        string passedMessage,
        string failedMessage) =>
        new(
            id,
            label,
            passed ? "passed" : "failed",
            passed ? maxPoints : 0,
            maxPoints,
            passed ? passedMessage : failedMessage);

    private static WebsiteQualityCheck PerformanceCheck(int durationMs) => durationMs switch
    {
        <= 2500 => new(
            "response_time",
            "Tempo de resposta",
            "passed",
            10,
            10,
            "A checagem foi concluída em até 2,5 segundos."),
        <= 5000 => new(
            "response_time",
            "Tempo de resposta",
            "warning",
            5,
            10,
            "A checagem levou entre 2,5 e 5 segundos."),
        _ => new(
            "response_time",
            "Tempo de resposta",
            "failed",
            0,
            10,
            "A checagem levou mais de 5 segundos.")
    };

    private static Regex CreatePattern(string pattern) =>
        new(
            pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
            TimeSpan.FromMilliseconds(100));
}

public sealed record WebsiteQualificationSignals(
    string PresenceStatus,
    string MobileStatus,
    string QualityStatus,
    IReadOnlyList<WebsiteQualityCheck> Checks);

public static class WebsiteQualificationSignalPolicy
{
    public static LeadQualificationInput Apply(
        LeadQualificationInput input,
        WebsiteQualificationSignals? signals)
    {
        if (signals is null || signals.PresenceStatus != "verified")
        {
            return input;
        }

        var mobileWorksWell = signals.MobileStatus switch
        {
            "ready" => true,
            "needs_attention" => false,
            _ => input.WebsiteWorksWellOnMobile
        };
        var responseTimeIssue = signals.Checks.Any(check =>
            check.Id == "response_time" && check.Status != "passed");
        var diagnosedIssue = signals.QualityStatus is "needs_attention" or "critical";

        return input with
        {
            HasOwnWebsite = true,
            WebsiteWorksWellOnMobile = mobileWorksWell,
            WebsiteIsSlowOrHardToNavigate = input.WebsiteIsSlowOrHardToNavigate
                || responseTimeIssue
                || signals.MobileStatus == "needs_attention",
            ProblemHasDemonstrableEvidence = input.ProblemHasDemonstrableEvidence || diagnosedIssue
        };
    }
}
