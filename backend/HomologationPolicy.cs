public static class HomologationPolicy
{
    public const string EnvironmentName = "Staging";
    private const int MinimumSecretLength = 32;

    public static IReadOnlyList<string> Validate(
        IConfiguration configuration,
        string environmentName)
    {
        if (!string.Equals(environmentName, EnvironmentName, StringComparison.OrdinalIgnoreCase))
        {
            return Array.Empty<string>();
        }

        var errors = new List<string>();
        if (!configuration.GetValue("Proxy:TrustForwardedHeaders", false))
        {
            errors.Add("Proxy:TrustForwardedHeaders must be true in Staging.");
        }

        if (!configuration.GetValue("AdminAuth:RequireHttps", false))
        {
            errors.Add("AdminAuth:RequireHttps must be true in Staging.");
        }

        RequireHttpsUrl(configuration["AdminAuth:AllowedOrigin"], "AdminAuth:AllowedOrigin", errors);
        RequireHttpsUrl(configuration["Preview:PublicBaseUrl"], "Preview:PublicBaseUrl", errors);

        var secrets = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["Database:Password"] = configuration["Database:Password"],
            ["AdminAuth:Password"] = configuration["AdminAuth:Password"],
            ["Automation:ApiKey"] = configuration["Automation:ApiKey"],
            [AutomationAuthorization.CnpjImportConfigurationKey] =
                configuration[AutomationAuthorization.CnpjImportConfigurationKey],
            [DataRetentionPolicy.SuppressionHashConfigurationKey] =
                configuration[DataRetentionPolicy.SuppressionHashConfigurationKey]
        };
        foreach (var secret in secrets)
        {
            if (!IsStrongSecret(secret.Value))
            {
                errors.Add($"{secret.Key} must contain at least {MinimumSecretLength} non-placeholder characters.");
            }
        }

        var configuredValues = secrets
            .Where(secret => IsStrongSecret(secret.Value))
            .Select(secret => secret.Value!)
            .ToArray();
        if (configuredValues.Distinct(StringComparer.Ordinal).Count() != configuredValues.Length)
        {
            errors.Add("Database, admin, automation, CNPJ import and suppression credentials must be distinct.");
        }

        return errors;
    }

    public static bool IsStrongSecret(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length >= MinimumSecretLength
        && !value.Contains("replace-with", StringComparison.OrdinalIgnoreCase)
        && !value.Contains("change-me", StringComparison.OrdinalIgnoreCase);

    private static void RequireHttpsUrl(
        string? value,
        string key,
        ICollection<string> errors)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            errors.Add($"{key} must be an absolute HTTPS URL without user information.");
        }
    }
}
