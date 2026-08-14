using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

public sealed record CnpjOpenDataImportRequest(
    string Cnpj,
    string LegalName,
    string? TradeName,
    string PrimaryCnaeCode,
    string PrimaryCnaeDescription,
    string City,
    string State,
    string RegistrationStatusCode,
    DateOnly? ObtainedAt,
    string SourceUrl);

public sealed record OpenStreetMapSearchRequest(
    string BusinessName,
    string City,
    string State);

public sealed record OpenStreetMapCandidate(
    long PlaceId,
    string OsmType,
    long OsmId,
    string DisplayName,
    decimal Latitude,
    decimal Longitude,
    string Category,
    string Type,
    string SourceUrl);

public sealed record LicensedDomainSearchRequest(
    string BusinessName,
    string City,
    string State);

public sealed record DomainCandidate(
    string Title,
    string Url,
    string Domain);

public sealed record RealSourceStatusResponse(
    bool Enabled,
    bool CnpjOpenDataReady,
    bool OpenStreetMapReady,
    bool LicensedSearchReady,
    string LicensedSearchProvider,
    bool GooglePlacesReady);

public static class RealSourcePolicy
{
    public const string CnpjOpenData = "cnpj_open_data";
    public const string OpenStreetMap = "openstreetmap";
    public const string LicensedSearch = "licensed_search";
    public const string BraveProvider = "brave";

    private const string OfficialCnpjHost = "arquivos.receitafederal.gov.br";
    private const string NominatimHost = "nominatim.openstreetmap.org";
    private const string BraveHost = "api.search.brave.com";

    public static bool IsEnabled(IConfiguration configuration) =>
        configuration.GetValue("RealSources:Enabled", false);

    public static bool IsOpenStreetMapReady(IConfiguration configuration) =>
        IsEnabled(configuration)
        && TryGetContactEmail(configuration, out _)
        && TryGetOpenStreetMapEndpoint(configuration, out _);

    public static bool IsCnpjOpenDataReady(IConfiguration configuration) =>
        IsEnabled(configuration)
        && IsUsableSecret(configuration[AutomationAuthorization.CnpjImportConfigurationKey]);

    public static bool IsLicensedSearchReady(IConfiguration configuration) =>
        IsEnabled(configuration)
        && string.Equals(
            configuration["Search:Provider"],
            BraveProvider,
            StringComparison.OrdinalIgnoreCase)
        && IsUsableSecret(configuration["Search:ApiKey"])
        && TryGetBraveEndpoint(configuration, out _);

    public static RealSourceStatusResponse GetStatus(IConfiguration configuration) => new(
        IsEnabled(configuration),
        IsCnpjOpenDataReady(configuration),
        IsOpenStreetMapReady(configuration),
        IsLicensedSearchReady(configuration),
        configuration["Search:Provider"]?.Trim().ToLowerInvariant() ?? string.Empty,
        GooglePlacesPolicy.IsReady(configuration));

    public static IReadOnlyList<string> ValidateCnpjImport(
        CnpjOpenDataImportRequest request,
        IConfiguration configuration)
    {
        var errors = new List<string>();
        if (!IsEnabled(configuration))
        {
            errors.Add("Real source integrations are disabled.");
        }

        RequireText(request.LegalName, "legalName", errors);
        RequireText(request.PrimaryCnaeCode, "primaryCnaeCode", errors);
        RequireText(request.PrimaryCnaeDescription, "primaryCnaeDescription", errors);
        RequireText(request.City, "city", errors);
        RequireText(request.State, "state", errors);

        if (!string.IsNullOrWhiteSpace(request.PrimaryCnaeCode)
            && (request.PrimaryCnaeCode.Trim().Length != 7
                || !request.PrimaryCnaeCode.Trim().All(char.IsAsciiDigit)))
        {
            errors.Add("primaryCnaeCode must contain exactly 7 digits.");
        }

        if (!string.IsNullOrWhiteSpace(request.State)
            && (request.State.Trim().Length != 2 || !request.State.Trim().All(char.IsLetter)))
        {
            errors.Add("state must contain exactly 2 letters.");
        }

        var cnpj = NormalizeCnpj(request.Cnpj);
        if (!IsValidCnpj(cnpj))
        {
            errors.Add("cnpj must contain a valid 14-position numeric or alphanumeric CNPJ.");
        }

        if (!string.Equals(request.RegistrationStatusCode?.Trim(), "02", StringComparison.Ordinal))
        {
            errors.Add("registrationStatusCode must be 02 (active). Inactive registrations are not imported.");
        }

        if (request.ObtainedAt is null)
        {
            errors.Add("obtainedAt is required.");
        }
        else if (request.ObtainedAt.Value > DateOnly.FromDateTime(DateTime.UtcNow))
        {
            errors.Add("obtainedAt cannot be in the future.");
        }

        if (!IsOfficialCnpjSourceUrl(request.SourceUrl))
        {
            errors.Add("sourceUrl must use the official Receita Federal CNPJ open-data repository.");
        }

        return errors;
    }

    public static CreateTestBusinessRequest ToBusinessImport(CnpjOpenDataImportRequest request)
    {
        var displayName = string.IsNullOrWhiteSpace(request.TradeName)
            ? request.LegalName
            : request.TradeName;
        return new CreateTestBusinessRequest(
            displayName,
            $"{request.PrimaryCnaeCode.Trim()} — {request.PrimaryCnaeDescription.Trim()}",
            request.City,
            request.State,
            "Receita Federal — Dados Abertos do CNPJ",
            request.ObtainedAt,
            LegalName: request.LegalName,
            SourceUrl: request.SourceUrl,
            WebsiteUrl: null,
            IsFictitious: false,
            SourceType: CnpjOpenData,
            ExternalId: NormalizeCnpj(request.Cnpj));
    }

    public static bool IsOfficialCnpjSourceUrl(string? value)
    {
        if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, OfficialCnpjHost, StringComparison.OrdinalIgnoreCase)
            || !uri.IsDefaultPort
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var prefixes = new[]
        {
            "/dados/cnpj/dados_abertos_cnpj/",
            "/cnpj/dados_abertos_cnpj/"
        };
        var prefix = prefixes.FirstOrDefault(candidate =>
            uri.AbsolutePath.StartsWith(candidate, StringComparison.OrdinalIgnoreCase));
        if (prefix is null)
        {
            return false;
        }

        var snapshot = uri.AbsolutePath[prefix.Length..].Trim('/');
        return !snapshot.Contains('/')
            && DateOnly.TryParseExact(
                $"{snapshot}-01",
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _);
    }

    public static bool IsValidCnpj(string? value)
    {
        var cnpj = NormalizeCnpj(value);
        if (cnpj.Length != 14
            || !cnpj[..12].All(character => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character))
            || !cnpj[12..].All(char.IsAsciiDigit)
            || cnpj.All(character => character == cnpj[0]))
        {
            return false;
        }

        return CalculateCnpjDigit(cnpj[..12]) == cnpj[12] - '0'
            && CalculateCnpjDigit(cnpj[..13]) == cnpj[13] - '0';
    }

    public static string NormalizeCnpj(string? value) =>
        new((value ?? string.Empty)
            .Where(character => character is not ('.' or '/' or '-') && !char.IsWhiteSpace(character))
            .Select(char.ToUpperInvariant)
            .ToArray());

    public static IReadOnlyList<string> ValidateLookupFields(
        string? businessName,
        string? city,
        string? state)
    {
        var errors = new List<string>();
        ValidateLookupText(businessName, "businessName", 120, errors);
        ValidateLookupText(city, "city", 80, errors);
        ValidateLookupText(state, "state", 2, errors, exactLength: true);
        return errors;
    }

    public static bool TryGetOpenStreetMapEndpoint(
        IConfiguration configuration,
        out Uri endpoint)
    {
        var value = configuration["RealSources:OpenStreetMapEndpoint"]
            ?? "https://nominatim.openstreetmap.org/search";
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            && parsed.Scheme == Uri.UriSchemeHttps
            && string.Equals(parsed.Host, NominatimHost, StringComparison.OrdinalIgnoreCase)
            && parsed.AbsolutePath == "/search"
            && parsed.IsDefaultPort
            && string.IsNullOrEmpty(parsed.UserInfo)
            && string.IsNullOrEmpty(parsed.Query)
            && string.IsNullOrEmpty(parsed.Fragment))
        {
            endpoint = parsed;
            return true;
        }

        endpoint = null!;
        return false;
    }

    public static bool TryGetBraveEndpoint(IConfiguration configuration, out Uri endpoint)
    {
        var value = configuration["Search:Endpoint"]
            ?? "https://api.search.brave.com/res/v1/web/search";
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed)
            && parsed.Scheme == Uri.UriSchemeHttps
            && string.Equals(parsed.Host, BraveHost, StringComparison.OrdinalIgnoreCase)
            && parsed.AbsolutePath == "/res/v1/web/search"
            && parsed.IsDefaultPort
            && string.IsNullOrEmpty(parsed.UserInfo)
            && string.IsNullOrEmpty(parsed.Query)
            && string.IsNullOrEmpty(parsed.Fragment))
        {
            endpoint = parsed;
            return true;
        }

        endpoint = null!;
        return false;
    }

    public static bool TryGetContactEmail(IConfiguration configuration, out string email)
    {
        email = configuration["RealSources:ContactEmail"]?.Trim() ?? string.Empty;
        return MailAddress.TryCreate(email, out _);
    }

    private static bool IsUsableSecret(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && value.Length >= 16
        && !value.Contains("replace-with", StringComparison.OrdinalIgnoreCase);

    private static int CalculateCnpjDigit(string prefix)
    {
        var weights = prefix.Length == 12
            ? new[] { 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 }
            : new[] { 6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2 };
        var total = prefix.Select((character, index) => (character - 48) * weights[index]).Sum();
        var remainder = total % 11;
        return remainder < 2 ? 0 : 11 - remainder;
    }

    private static void RequireText(string? value, string field, ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required.");
        }
    }

    private static void ValidateLookupText(
        string? value,
        string field,
        int maximumLength,
        ICollection<string> errors,
        bool exactLength = false)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required.");
            return;
        }

        var length = value.Trim().Length;
        if ((exactLength && length != maximumLength) || (!exactLength && length > maximumLength))
        {
            errors.Add(exactLength
                ? $"{field} must contain exactly {maximumLength} characters."
                : $"{field} must contain at most {maximumLength} characters.");
        }
    }
}

public static class RealSourceEndpoints
{
    private const int MaximumResponseBytes = 256 * 1024;

    public static async Task<IResult> ImportCnpjAsync(
        HttpRequest httpRequest,
        IConfiguration configuration,
        CnpjOpenDataImportRequest request,
        CancellationToken cancellationToken)
    {
        if (!AutomationAuthorization.IsCnpjImportAuthorized(httpRequest, configuration))
        {
            return Results.Unauthorized();
        }

        if (!RealSourcePolicy.IsCnpjOpenDataReady(configuration))
        {
            return Unavailable(
                "cnpj_open_data_not_configured",
                "CNPJ open-data import is disabled or missing a dedicated non-placeholder credential.");
        }

        var errors = RealSourcePolicy.ValidateCnpjImport(request, configuration);
        if (errors.Count > 0)
        {
            return ValidationFailure("The CNPJ open-data record was rejected.", errors);
        }

        return await BusinessRepository.CreateTestBusinessAsync(
            configuration,
            RealSourcePolicy.ToBusinessImport(request),
            cancellationToken,
            allowOfficialRealSource: true);
    }

    public static async Task<IResult> SearchOpenStreetMapAsync(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        IMemoryCache cache,
        OpenStreetMapSearchRequest request,
        CancellationToken cancellationToken)
    {
        var errors = RealSourcePolicy.ValidateLookupFields(
            request.BusinessName,
            request.City,
            request.State);
        if (errors.Count > 0)
        {
            return ValidationFailure("The OpenStreetMap lookup is invalid.", errors);
        }

        if (!RealSourcePolicy.IsOpenStreetMapReady(configuration)
            || !RealSourcePolicy.TryGetOpenStreetMapEndpoint(configuration, out var endpoint)
            || !RealSourcePolicy.TryGetContactEmail(configuration, out var contactEmail))
        {
            return Unavailable(
                "openstreetmap_not_configured",
                "OpenStreetMap lookup is disabled or missing a valid operator contact email.");
        }

        var query = $"{request.BusinessName.Trim()}, {request.City.Trim()}, {request.State.Trim()}, Brasil";
        var cacheKey = "osm:" + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(query.ToLowerInvariant())));
        if (cache.TryGetValue(cacheKey, out IReadOnlyList<OpenStreetMapCandidate>? cached)
            && cached is not null)
        {
            return Results.Ok(OpenStreetMapResponse(cached, cachedResult: true));
        }

        var uri = BuildUri(endpoint, new Dictionary<string, string>
        {
            ["q"] = query,
            ["format"] = "jsonv2",
            ["limit"] = "5",
            ["countrycodes"] = "br",
            ["addressdetails"] = "0"
        });
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, uri);
        httpRequest.Headers.TryAddWithoutValidation(
            "User-Agent",
            $"VitrineFlow/0.1 (contact: {contactEmail})");

        try
        {
            var client = httpClientFactory.CreateClient("openstreetmap");
            using var response = await client.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return UpstreamFailure("OpenStreetMap", response.StatusCode);
            }

            using var json = await ReadLimitedJsonAsync(response, cancellationToken);
            var candidates = ParseOpenStreetMapCandidates(json);
            cache.Set(cacheKey, candidates, TimeSpan.FromHours(24));
            return Results.Ok(OpenStreetMapResponse(candidates, cachedResult: false));
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TaskCanceledException
            or InvalidDataException
            or JsonException)
        {
            return Unavailable("openstreetmap_unavailable", "OpenStreetMap could not be queried safely.");
        }
    }

    public static async Task<IResult> SearchLicensedDomainsAsync(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        LicensedDomainSearchRequest request,
        CancellationToken cancellationToken)
    {
        var errors = RealSourcePolicy.ValidateLookupFields(
            request.BusinessName,
            request.City,
            request.State);
        if (errors.Count > 0)
        {
            return ValidationFailure("The licensed domain search is invalid.", errors);
        }

        if (!RealSourcePolicy.IsLicensedSearchReady(configuration)
            || !RealSourcePolicy.TryGetBraveEndpoint(configuration, out var endpoint))
        {
            return Unavailable(
                "licensed_search_not_configured",
                "Licensed search is disabled or missing the Brave provider credential.");
        }

        var apiKey = configuration["Search:ApiKey"]!;
        var query = $"\"{request.BusinessName.Trim()}\" {request.City.Trim()} {request.State.Trim()} site:.br";
        var uri = BuildUri(endpoint, new Dictionary<string, string>
        {
            ["q"] = query,
            ["count"] = "5",
            ["country"] = "br",
            ["search_lang"] = "pt-br",
            ["safesearch"] = "strict"
        });
        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, uri);
        httpRequest.Headers.Accept.ParseAdd("application/json");
        httpRequest.Headers.TryAddWithoutValidation("X-Subscription-Token", apiKey);

        try
        {
            var client = httpClientFactory.CreateClient("licensed-search");
            using var response = await client.SendAsync(
                httpRequest,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return UpstreamFailure("Licensed search", response.StatusCode);
            }

            using var json = await ReadLimitedJsonAsync(response, cancellationToken);
            var candidates = ParseDomainCandidates(json);
            return Results.Ok(new
            {
                sourceType = RealSourcePolicy.LicensedSearch,
                provider = RealSourcePolicy.BraveProvider,
                persisted = false,
                requiresHumanConfirmation = true,
                candidates
            });
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TaskCanceledException
            or InvalidDataException
            or JsonException)
        {
            return Unavailable("licensed_search_unavailable", "Licensed search could not be queried safely.");
        }
    }

    public static IReadOnlyList<OpenStreetMapCandidate> ParseOpenStreetMapCandidates(JsonDocument json)
    {
        if (json.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("OpenStreetMap response must be an array.");
        }

        var candidates = new List<OpenStreetMapCandidate>();
        foreach (var item in json.RootElement.EnumerateArray().Take(5))
        {
            if (!TryGetInt64(item, "place_id", out var placeId)
                || !TryGetInt64(item, "osm_id", out var osmId)
                || !TryGetDecimal(item, "lat", out var latitude)
                || !TryGetDecimal(item, "lon", out var longitude))
            {
                continue;
            }

            var osmType = GetString(item, "osm_type");
            var typePrefix = osmType switch
            {
                "node" => "node",
                "way" => "way",
                "relation" => "relation",
                _ => null
            };
            if (typePrefix is null)
            {
                continue;
            }

            candidates.Add(new OpenStreetMapCandidate(
                placeId,
                osmType,
                osmId,
                GetString(item, "display_name"),
                latitude,
                longitude,
                GetString(item, "category") is { Length: > 0 } category
                    ? category
                    : GetString(item, "class"),
                GetString(item, "type"),
                $"https://www.openstreetmap.org/{typePrefix}/{osmId}"));
        }

        return candidates;
    }

    public static IReadOnlyList<DomainCandidate> ParseDomainCandidates(JsonDocument json)
    {
        if (!json.RootElement.TryGetProperty("web", out var web)
            || !web.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<DomainCandidate>();
        }

        var candidates = new List<DomainCandidate>();
        var domains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in results.EnumerateArray())
        {
            var rawUrl = GetString(item, "url");
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")
                || IPAddress.TryParse(uri.Host, out _)
                || !string.IsNullOrEmpty(uri.UserInfo)
                || !uri.Host.Contains('.')
                || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
                || !domains.Add(uri.IdnHost))
            {
                continue;
            }

            candidates.Add(new DomainCandidate(
                GetString(item, "title"),
                uri.GetLeftPart(UriPartial.Path),
                uri.IdnHost));
            if (candidates.Count == 5)
            {
                break;
            }
        }

        return candidates;
    }

    private static object OpenStreetMapResponse(
        IReadOnlyList<OpenStreetMapCandidate> candidates,
        bool cachedResult) => new
        {
            sourceType = RealSourcePolicy.OpenStreetMap,
            provider = "OpenStreetMap Nominatim",
            attribution = "© OpenStreetMap contributors",
            licenseUrl = "https://www.openstreetmap.org/copyright",
            cached = cachedResult,
            persisted = false,
            requiresHumanConfirmation = true,
            candidates
        };

    private static IResult ValidationFailure(string message, IReadOnlyList<string> errors) =>
        Results.BadRequest(new ApiError("validation_failed", message, errors));

    private static IResult Unavailable(string code, string message) =>
        Results.Json(
            new ApiError(code, message, Array.Empty<string>()),
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult UpstreamFailure(string provider, HttpStatusCode statusCode) =>
        Results.Json(
            new ApiError(
                "source_provider_error",
                $"{provider} returned an unsuccessful response.",
                new[] { $"HTTP status: {(int)statusCode}." }),
            statusCode: StatusCodes.Status502BadGateway);

    private static async Task<JsonDocument> ReadLimitedJsonAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > MaximumResponseBytes)
        {
            throw new InvalidDataException("External source response is too large.");
        }

        await response.Content.LoadIntoBufferAsync(MaximumResponseBytes);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private static Uri BuildUri(Uri endpoint, IReadOnlyDictionary<string, string> parameters)
    {
        var query = string.Join("&", parameters.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        return new UriBuilder(endpoint) { Query = query }.Uri;
    }

    private static bool TryGetInt64(JsonElement item, string property, out long value)
    {
        value = 0;
        if (!item.TryGetProperty(property, out var element))
        {
            return false;
        }

        return element.ValueKind == JsonValueKind.Number
            ? element.TryGetInt64(out value)
            : long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryGetDecimal(JsonElement item, string property, out decimal value)
    {
        value = 0;
        return item.TryGetProperty(property, out var element)
            && decimal.TryParse(
                element.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out value);
    }

    private static string GetString(JsonElement item, string property) =>
        item.TryGetProperty(property, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()?.Trim() ?? string.Empty
            : string.Empty;
}
