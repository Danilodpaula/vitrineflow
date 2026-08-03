using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

public sealed record NormalizedBusinessImport(
    string DisplayName,
    string Segment,
    string City,
    string State,
    string SourceName,
    DateOnly ObtainedAt,
    string? LegalName,
    string? SourceUrl,
    string? WebsiteUrl,
    string SourceType,
    string? ExternalId,
    string NormalizedName,
    string NormalizedSegment,
    string NormalizedCity,
    string NormalizedState);

public static class BusinessImportPolicy
{
    public const string FictitiousDataset = "fictitious_dataset";
    public const string ManualValidated = "manual_validated";

    private static readonly HashSet<string> AllowedSourceTypes = new(
        new[] { FictitiousDataset, ManualValidated },
        StringComparer.Ordinal);

    public static string NormalizeSourceType(string? sourceType) =>
        string.IsNullOrWhiteSpace(sourceType)
            ? FictitiousDataset
            : sourceType.Trim().ToLowerInvariant();

    public static string ConfidenceFor(string sourceType) =>
        sourceType == ManualValidated ? "manually_validated" : "fictitious_dataset";

    public static NormalizedBusinessImport Normalize(CreateTestBusinessRequest request)
    {
        var displayName = NormalizeDisplayText(request.DisplayName);
        var segment = NormalizeDisplayText(request.Segment);
        var city = NormalizeDisplayText(request.City);
        var state = NormalizeDisplayText(request.State).ToUpperInvariant();
        var sourceType = NormalizeSourceType(request.SourceType);

        return new NormalizedBusinessImport(
            displayName,
            segment,
            city,
            state,
            NormalizeDisplayText(request.SourceName),
            request.ObtainedAt!.Value,
            NormalizeOptionalText(request.LegalName),
            NormalizeOptionalText(request.SourceUrl),
            NormalizeOptionalText(request.WebsiteUrl),
            sourceType,
            NormalizeOptionalKey(request.ExternalId),
            NormalizeIdentityKey(displayName),
            NormalizeIdentityKey(segment),
            NormalizeIdentityKey(city),
            NormalizeIdentityKey(state));
    }

    public static string NormalizeDisplayText(string value) =>
        Regex.Replace(value.Trim(), @"\s+", " ");

    public static string NormalizeIdentityKey(string value)
    {
        var decomposed = NormalizeDisplayText(value).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        var pendingSeparator = false;

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                if (pendingSeparator && builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(char.ToLowerInvariant(character));
                pendingSeparator = false;
            }
            else
            {
                pendingSeparator = true;
            }
        }

        return builder.ToString();
    }

    public static IReadOnlyList<string> Validate(CreateTestBusinessRequest request)
    {
        var errors = new List<string>();

        RequireText(request.DisplayName, "displayName", errors);
        RequireText(request.Segment, "segment", errors);
        RequireText(request.City, "city", errors);
        RequireText(request.State, "state", errors);
        RequireText(request.SourceName, "sourceName", errors);

        if (request.ObtainedAt is null)
        {
            errors.Add("obtainedAt is required.");
        }
        else if (request.ObtainedAt.Value > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors.Add("obtainedAt cannot be in the future.");
        }

        var sourceType = NormalizeSourceType(request.SourceType);
        if (!AllowedSourceTypes.Contains(sourceType))
        {
            errors.Add(
                $"sourceType must be {FictitiousDataset} or {ManualValidated}; real sources require an explicit future allowlist.");
        }

        if (!request.IsFictitious)
        {
            errors.Add("Only fictitious or manually validated local records are enabled in this controlled import.");
        }

        if (!string.IsNullOrWhiteSpace(request.SourceUrl)
            && (!Uri.TryCreate(request.SourceUrl.Trim(), UriKind.Absolute, out var sourceUri)
                || sourceUri.Scheme is not ("http" or "https")))
        {
            errors.Add("sourceUrl must be an absolute HTTP or HTTPS URL when provided.");
        }

        if (!string.IsNullOrWhiteSpace(request.ExternalId)
            && request.ExternalId.Trim().Length > 160)
        {
            errors.Add("externalId must contain at most 160 characters.");
        }

        return errors;
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : NormalizeDisplayText(value);

    private static string? NormalizeOptionalKey(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

    private static void RequireText(string value, string fieldName, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
        }
    }
}
