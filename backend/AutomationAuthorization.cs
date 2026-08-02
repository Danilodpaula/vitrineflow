using System.Security.Cryptography;
using System.Text;

public static class AutomationAuthorization
{
    public const string HeaderName = "X-VitrineFlow-Automation-Key";

    public static bool IsAuthorized(HttpRequest request, IConfiguration configuration)
    {
        var expected = configuration["Automation:ApiKey"];
        var provided = request.Headers[HeaderName].ToString();

        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(provided))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(provided));
    }
}
