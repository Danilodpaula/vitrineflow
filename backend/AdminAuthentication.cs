using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

public sealed record AdminLoginRequest(string Username, string Password);

public sealed record AdminSessionResponse(
    bool Authenticated,
    string? User,
    string CsrfToken,
    bool AuthenticationConfigured);

public sealed class SkipAdminAntiforgeryMetadata;

public static class AdminCredentialPolicy
{
    public const int MinimumPasswordLength = 16;
    public const int MaximumPasswordLength = 256;
    public const string DefaultUsername = "danilo";
    public const string CredentialVersionClaimType = "vitrineflow:credential-version";

    public static string GetUsername(IConfiguration configuration) =>
        configuration["AdminAuth:Username"]?.Trim() ?? DefaultUsername;

    public static string? GetPassword(IConfiguration configuration) =>
        configuration["AdminAuth:Password"];

    public static bool IsConfigured(IConfiguration configuration)
    {
        var username = GetUsername(configuration);
        var password = GetPassword(configuration);
        return !string.IsNullOrWhiteSpace(username)
            && IsAcceptablePassword(password);
    }

    public static bool IsAcceptablePassword(string? password) =>
        !string.IsNullOrWhiteSpace(password)
        && password.Length is >= MinimumPasswordLength and <= MaximumPasswordLength
        && !password.Contains("replace-with", StringComparison.OrdinalIgnoreCase);

    public static bool Verify(
        IConfiguration configuration,
        string? providedUsername,
        string? providedPassword)
    {
        if (!IsConfigured(configuration)
            || string.IsNullOrWhiteSpace(providedUsername)
            || string.IsNullOrEmpty(providedPassword)
            || providedUsername.Length > 100
            || providedPassword.Length > MaximumPasswordLength)
        {
            return false;
        }

        var usernameMatches = FixedTimeEquals(
            GetUsername(configuration).ToLowerInvariant(),
            providedUsername.Trim().ToLowerInvariant());
        var passwordMatches = FixedTimeEquals(GetPassword(configuration)!, providedPassword);
        return usernameMatches & passwordMatches;
    }

    public static int GetSessionHours(IConfiguration configuration) =>
        Math.Clamp(configuration.GetValue("AdminAuth:SessionHours", 8), 1, 24);

    public static string? GetCredentialVersion(IConfiguration configuration)
    {
        if (!IsConfigured(configuration))
        {
            return null;
        }

        var credential = $"{GetUsername(configuration).ToLowerInvariant()}\n{GetPassword(configuration)}";
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(credential)));
    }

    public static bool IsPrincipalCurrent(
        ClaimsPrincipal principal,
        IConfiguration configuration)
    {
        var expected = GetCredentialVersion(configuration);
        var actual = principal.FindFirstValue(CredentialVersionClaimType);
        return expected is not null
            && actual is not null
            && FixedTimeEquals(expected, actual);
    }

    public static string GetAllowedOrigin(IConfiguration configuration)
    {
        var configured = configuration["AdminAuth:AllowedOrigin"]?.Trim();
        return Uri.TryCreate(configured, UriKind.Absolute, out var origin)
            && origin.Scheme is "http" or "https"
            ? origin.GetLeftPart(UriPartial.Authority)
            : "http://localhost:5173";
    }

    private static bool FixedTimeEquals(string expected, string provided)
    {
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }
}

public static class AuthenticatedActorPolicy
{
    public static string Resolve(HttpContext context, IConfiguration configuration)
    {
        var configuredUsername = AdminCredentialPolicy.GetUsername(configuration);
        var authenticatedUsername = context.User.Identity?.IsAuthenticated == true
            ? context.User.Identity.Name?.Trim()
            : null;

        if (string.IsNullOrWhiteSpace(authenticatedUsername)
            || !string.Equals(
                authenticatedUsername,
                configuredUsername,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException(
                "A current authenticated admin identity is required for audited operations.");
        }

        return configuredUsername;
    }
}

public static class AdminAntiforgeryPolicy
{
    public static bool RequiresValidation(string method, bool explicitlySkipped) =>
        !explicitlySkipped
        && method is not ("GET" or "HEAD" or "OPTIONS" or "TRACE");
}

public static class AdminAuthenticationEndpoints
{
    public static IResult GetSession(
        HttpContext context,
        IConfiguration configuration,
        IAntiforgery antiforgery)
    {
        PreventCaching(context.Response);
        var tokens = antiforgery.GetAndStoreTokens(context);
        return Results.Ok(new AdminSessionResponse(
            context.User.Identity?.IsAuthenticated == true,
            context.User.Identity?.IsAuthenticated == true ? context.User.Identity.Name : null,
            tokens.RequestToken ?? throw new InvalidOperationException("Could not create the antiforgery token."),
            AdminCredentialPolicy.IsConfigured(configuration)));
    }

    public static async Task<IResult> LoginAsync(
        HttpContext context,
        IConfiguration configuration,
        AdminLoginRequest request)
    {
        PreventCaching(context.Response);
        if (!AdminCredentialPolicy.IsConfigured(configuration))
        {
            return Results.Problem(
                title: "Admin authentication is not configured",
                detail: $"Configure a password with at least {AdminCredentialPolicy.MinimumPasswordLength} characters.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        if (!AdminCredentialPolicy.Verify(configuration, request.Username, request.Password))
        {
            return Results.Unauthorized();
        }

        var username = AdminCredentialPolicy.GetUsername(configuration);
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, username),
            new Claim(ClaimTypes.Name, username),
            new Claim(ClaimTypes.Role, "Administrator"),
            new Claim(
                AdminCredentialPolicy.CredentialVersionClaimType,
                AdminCredentialPolicy.GetCredentialVersion(configuration)!)
        };
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        var expiresAt = DateTimeOffset.UtcNow.AddHours(
            AdminCredentialPolicy.GetSessionHours(configuration));
        await context.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties
            {
                AllowRefresh = true,
                ExpiresUtc = expiresAt,
                IsPersistent = false
            });

        return Results.Ok(new { authenticated = true, user = username, expiresAt });
    }

    public static async Task<IResult> LogoutAsync(HttpContext context)
    {
        PreventCaching(context.Response);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.Ok(new { authenticated = false });
    }

    public static bool IsAdminOrAutomationAuthorized(
        HttpContext context,
        IConfiguration configuration) =>
        context.User.Identity?.IsAuthenticated == true
        || AutomationAuthorization.IsAuthorized(context.Request, configuration);

    private static void PreventCaching(HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
    }
}
