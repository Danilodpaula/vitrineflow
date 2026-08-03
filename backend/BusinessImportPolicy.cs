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

        return errors;
    }

    private static void RequireText(string value, string fieldName, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
        }
    }
}
