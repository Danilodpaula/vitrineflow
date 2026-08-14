using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

public sealed record GooglePlacesMatchRequest(
    string BusinessName,
    string City,
    string State);

public sealed record GooglePlaceMatchCandidate(
    string PlaceId,
    string DisplayName,
    string FormattedAddress,
    string? WebsiteUri,
    string GoogleMapsUri,
    string BusinessStatus,
    string IdentityConfidence,
    double NameSimilarity);

public sealed record GooglePlacesLookupResult(
    IReadOnlyList<GooglePlaceMatchCandidate> Candidates,
    string Provider,
    string Attribution,
    bool Persisted,
    IReadOnlyList<string> PersistableFields,
    string ContentUsage);

public static class GooglePlacesPolicy
{
    public const int MaximumResponseBytes = 256 * 1024;

    public static bool IsReady(IConfiguration configuration)
    {
        var apiKey = configuration["GooglePlaces:ApiKey"];
        return RealSourcePolicy.IsEnabled(configuration)
            && configuration.GetValue("GooglePlaces:Enabled", false)
            && !string.IsNullOrWhiteSpace(apiKey)
            && apiKey.Length >= 16
            && !apiKey.Contains("replace-with", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> Validate(GooglePlacesMatchRequest request) =>
        RealSourcePolicy.ValidateLookupFields(request.BusinessName, request.City, request.State);

    public static IReadOnlyList<GooglePlaceMatchCandidate> ParseCandidates(
        JsonDocument document,
        string expectedName)
    {
        if (!document.RootElement.TryGetProperty("places", out var places)
            || places.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<GooglePlaceMatchCandidate>();
        }

        return places.EnumerateArray()
            .Take(5)
            .Select(place => ParseCandidate(place, expectedName))
            .Where(candidate => candidate is not null)
            .Cast<GooglePlaceMatchCandidate>()
            .OrderByDescending(candidate => candidate.IdentityConfidence == "high")
            .ThenByDescending(candidate => candidate.IdentityConfidence == "medium")
            .ThenByDescending(candidate => candidate.NameSimilarity)
            .ToArray();
    }

    public static double NameSimilarity(string expected, string candidate)
    {
        var expectedTokens = Tokens(expected);
        var candidateTokens = Tokens(candidate);
        if (expectedTokens.Count == 0 || candidateTokens.Count == 0)
        {
            return 0;
        }

        var intersection = expectedTokens.Intersect(candidateTokens).Count();
        var union = expectedTokens.Union(candidateTokens).Count();
        return union == 0 ? 0 : Math.Round((double)intersection / union, 3);
    }

    private static GooglePlaceMatchCandidate? ParseCandidate(
        JsonElement place,
        string expectedName)
    {
        var placeId = String(place, "id");
        var displayName = place.TryGetProperty("displayName", out var display)
            ? String(display, "text")
            : null;
        var googleMapsUri = String(place, "googleMapsUri");
        if (string.IsNullOrWhiteSpace(placeId)
            || string.IsNullOrWhiteSpace(displayName)
            || string.IsNullOrWhiteSpace(googleMapsUri))
        {
            return null;
        }

        var similarity = NameSimilarity(expectedName, displayName);
        var confidence = similarity switch
        {
            >= 0.8 => "high",
            >= 0.5 => "medium",
            _ => "low"
        };

        return new GooglePlaceMatchCandidate(
            placeId,
            displayName,
            String(place, "formattedAddress") ?? string.Empty,
            String(place, "websiteUri"),
            googleMapsUri,
            String(place, "businessStatus") ?? string.Empty,
            confidence,
            similarity);
    }

    private static HashSet<string> Tokens(string value)
    {
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            builder.Append(char.IsLetterOrDigit(character)
                ? char.ToLowerInvariant(character)
                : ' ');
        }

        return builder
            .ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(token => token.Length > 1)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static string? String(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;
}

public sealed class GooglePlacesClient(
    IConfiguration configuration,
    IHttpClientFactory httpClientFactory)
{
    private static readonly Uri SearchEndpoint =
        new("https://places.googleapis.com/v1/places:searchText");

    public async Task<GooglePlacesLookupResult> MatchAsync(
        GooglePlacesMatchRequest request,
        CancellationToken cancellationToken)
    {
        var errors = GooglePlacesPolicy.Validate(request);
        if (errors.Count > 0)
        {
            throw new GooglePlacesException("validation_failed", errors);
        }

        if (!GooglePlacesPolicy.IsReady(configuration))
        {
            throw new GooglePlacesException(
                "google_places_not_configured",
                ["Google Places is disabled or missing its server-side credential."]);
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, SearchEndpoint);
        message.Headers.TryAddWithoutValidation(
            "X-Goog-Api-Key",
            configuration["GooglePlaces:ApiKey"]);
        message.Headers.TryAddWithoutValidation(
            "X-Goog-FieldMask",
            "places.id,places.displayName,places.formattedAddress,places.websiteUri,places.googleMapsUri,places.businessStatus");
        message.Content = JsonContent.Create(new
        {
            textQuery = $"{request.BusinessName.Trim()}, {request.City.Trim()}, {request.State.Trim()}, Brasil",
            pageSize = 5,
            languageCode = "pt-BR",
            regionCode = "BR"
        });

        var client = httpClientFactory.CreateClient("google-places");
        using var response = await client.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new GooglePlacesException(
                "google_places_provider_error",
                [$"Google Places returned HTTP {(int)response.StatusCode}."]);
        }

        if (response.Content.Headers.ContentLength > GooglePlacesPolicy.MaximumResponseBytes)
        {
            throw new GooglePlacesException(
                "google_places_response_too_large",
                ["Google Places returned more data than the configured safety limit."]);
        }

        await response.Content.LoadIntoBufferAsync(GooglePlacesPolicy.MaximumResponseBytes);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        return new GooglePlacesLookupResult(
            GooglePlacesPolicy.ParseCandidates(document, request.BusinessName),
            "google_places_api_new",
            "Google Maps",
            false,
            ["placeId", "identityConfidence", "nameSimilarity", "observedAt"],
            "live_match_only; place_id_and_match_metadata_may_be_persisted");
    }
}

public sealed class GooglePlacesException(
    string code,
    IReadOnlyList<string> details) : Exception(code)
{
    public string Code { get; } = code;
    public IReadOnlyList<string> Details { get; } = details;
}

public static class GooglePlacesEndpoints
{
    public static async Task<IResult> MatchAsync(
        GooglePlacesClient client,
        GooglePlacesMatchRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Results.Ok(await client.MatchAsync(request, cancellationToken));
        }
        catch (GooglePlacesException exception)
        {
            var status = exception.Code switch
            {
                "validation_failed" => StatusCodes.Status400BadRequest,
                "google_places_not_configured" => StatusCodes.Status503ServiceUnavailable,
                _ => StatusCodes.Status502BadGateway
            };
            return Results.Json(
                new ApiError(exception.Code, "Google Places could not be queried safely.", exception.Details),
                statusCode: status);
        }
        catch (Exception exception) when (exception is HttpRequestException
            or TaskCanceledException
            or JsonException
            or InvalidDataException)
        {
            return Results.Json(
                new ApiError(
                    "google_places_unavailable",
                    "Google Places could not be queried safely.",
                    Array.Empty<string>()),
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }
}
