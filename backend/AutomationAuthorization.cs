using System.Security.Cryptography;
using System.Text;

public static class AutomationAuthorization
{
    public const string HeaderName = "X-VitrineFlow-Automation-Key";
    public const string CnpjImportConfigurationKey = "CnpjImport:ApiKey";

    public static bool IsAuthorized(HttpRequest request, IConfiguration configuration)
        => IsAuthorized(request, configuration["Automation:ApiKey"]);

    public static bool IsCnpjImportAuthorized(HttpRequest request, IConfiguration configuration)
        => IsAuthorized(request, configuration[CnpjImportConfigurationKey]);

    private static bool IsAuthorized(HttpRequest request, string? expected)
    {
        var provided = request.Headers[HeaderName].ToString();

        if (!IsUsableApiKey(expected) || string.IsNullOrWhiteSpace(provided))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected!),
            Encoding.UTF8.GetBytes(provided));
    }

    private static bool IsUsableApiKey(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length >= 16
        && !value.Contains("replace-with", StringComparison.OrdinalIgnoreCase);
}
