using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;

public enum EnrichmentConfidence
{
    High,
    Medium,
    Low,
    Blocked
}

public sealed record EnrichmentFieldEvidence(
    string Field,
    JsonElement Value,
    string SourceType,
    string SourceReference,
    DateTime ObservedAt,
    string ExtractorVersion,
    EnrichmentConfidence Confidence = EnrichmentConfidence.Medium,
    string? Attribution = null,
    string? LicenseReference = null,
    string? AuthorizationReference = null,
    DateTime? AuthorizedAt = null);

public sealed record EnrichmentRunRequest(
    Guid BusinessId,
    string IdempotencyKey,
    IReadOnlyList<EnrichmentFieldEvidence> Evidence,
    string Actor = "enrichment-service",
    string? InputFingerprint = null);

public sealed record EnrichmentEvidenceRecord(
    Guid Id,
    string Field,
    JsonElement Value,
    string SourceType,
    string SourceReference,
    DateTime ObservedAt,
    string ExtractorVersion,
    EnrichmentConfidence Confidence,
    string? Attribution,
    string? LicenseReference,
    string? AuthorizationReference,
    DateTime? AuthorizedAt);

public sealed record EnrichmentFieldProvenance(
    Guid EvidenceId,
    string SourceType,
    string SourceReference,
    DateTime ObservedAt,
    string ExtractorVersion,
    string? Attribution,
    string? LicenseReference,
    string? AuthorizationReference,
    DateTime? AuthorizedAt);

public sealed record EnrichedField(
    string Field,
    JsonElement? Value,
    EnrichmentConfidence Confidence,
    bool IsAssertion,
    bool HasConflict,
    string Decision,
    IReadOnlyList<EnrichmentFieldProvenance> Provenance);

public sealed record EnrichedPreviewDraft(
    string? BusinessName,
    string? Segment,
    string? Location,
    string? Website,
    string HeroTitle,
    string HeroIntroduction,
    IReadOnlyList<string> Services,
    IReadOnlyList<string> OmittedSections,
    bool CanComposeAutomatically,
    IReadOnlyDictionary<string, JsonElement> Assertions);

public sealed record EnrichmentComposition(
    string PolicyVersion,
    string ComposerVersion,
    DateTime GeneratedAt,
    string ContentFingerprint,
    IReadOnlyList<EnrichmentEvidenceRecord> Evidence,
    IReadOnlyList<EnrichedField> Fields,
    IReadOnlyList<string> Conflicts,
    EnrichedPreviewDraft Draft);

public sealed record EnrichmentRunResult(
    Guid RunId,
    Guid BusinessId,
    string IdempotencyKey,
    string InputFingerprint,
    string ContentFingerprint,
    string Status,
    string Actor,
    DateTime CompletedAt,
    bool WasReused,
    IReadOnlyList<EnrichmentEvidenceRecord> Evidence,
    IReadOnlyList<EnrichedField> Fields,
    IReadOnlyList<string> Conflicts,
    EnrichedPreviewDraft Draft);

public sealed class EnrichmentValidationException : Exception
{
    public EnrichmentValidationException(IReadOnlyList<string> errors)
        : base("The enrichment request did not satisfy the trusted-source policy.")
    {
        Errors = errors;
    }

    public IReadOnlyList<string> Errors { get; }
}

public sealed class EnrichmentIdempotencyConflictException : Exception
{
    public EnrichmentIdempotencyConflictException(Guid businessId, string idempotencyKey)
        : base($"Idempotency key '{idempotencyKey}' was already used with different enrichment content for business {businessId}.")
    {
        BusinessId = businessId;
        IdempotencyKey = idempotencyKey;
    }

    public Guid BusinessId { get; }

    public string IdempotencyKey { get; }
}

public static class EnrichmentPolicy
{
    public const string PolicyVersion = "trusted-preview-enrichment/1.1";
    public const string CnpjOpenData = "cnpj_open_data";
    public const string OfficialWebsite = "official_website";
    public const string ObservedWebsite = "observed_website";
    public const string OpenStreetMap = "openstreetmap";
    public const string ClientAuthorized = "client_authorized";
    public const string ValidatedFixture = "validated_fixture";
    public const string GooglePlaces = "google_places";
    public const string GooglePlaceMatchField = "google_place_match";

    private const int MaximumEvidenceCount = 500;
    private const int MaximumJsonBytes = 64 * 1024;
    private static readonly TimeSpan MaximumClockSkew = TimeSpan.FromMinutes(10);

    private static readonly HashSet<string> ContentSourceTypes = new(StringComparer.Ordinal)
    {
        CnpjOpenData,
        OfficialWebsite,
        ObservedWebsite,
        OpenStreetMap,
        ClientAuthorized,
        ValidatedFixture
    };

    private static readonly HashSet<string> PersistableSourceTypes = new(ContentSourceTypes, StringComparer.Ordinal)
    {
        GooglePlaces
    };

    private static readonly IReadOnlyDictionary<string, HashSet<string>> AllowedFieldsBySource =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            [CnpjOpenData] = Fields(
                "business_name",
                "legal_name",
                "segment",
                "location",
                "city",
                "state",
                "registration_status"),
            [OfficialWebsite] = Fields(
                "business_name",
                "segment",
                "location",
                "city",
                "state",
                "website",
                "description",
                "services",
                "opening_hours",
                "tagline"),
            [ObservedWebsite] = Fields("website"),
            [OpenStreetMap] = Fields(
                "business_name",
                "location",
                "city",
                "state",
                "latitude",
                "longitude",
                "category"),
            [ClientAuthorized] = Fields(
                "business_name",
                "legal_name",
                "segment",
                "location",
                "city",
                "state",
                "website",
                "description",
                "services",
                "opening_hours",
                "tagline",
                "assets",
                "photos",
                "images",
                "logo",
                "reviews",
                "testimonials"),
            [ValidatedFixture] = Fields(
                "business_name",
                "legal_name",
                "segment",
                "location",
                "city",
                "state"),
            [GooglePlaces] = Fields(GooglePlaceMatchField)
        };

    private static readonly HashSet<string> LicensedContentFields = Fields(
        "assets",
        "photos",
        "images",
        "logo",
        "reviews",
        "testimonials");

    private static readonly HashSet<string> GoogleMetadataProperties = Fields(
        "place_id",
        "placeid",
        "matched",
        "match_status",
        "matchstatus",
        "match_score",
        "matchscore",
        "match_confidence",
        "matchconfidence",
        "match_method",
        "matchmethod",
        "match_version",
        "matchversion",
        "identity_confidence",
        "identityconfidence",
        "name_similarity",
        "namesimilarity",
        "observed_at",
        "observedat",
        "candidate_count",
        "candidatecount");

    private static readonly HashSet<string> ForbiddenTokens = Fields(
        "cpf",
        "socio",
        "socios",
        "partner",
        "partners",
        "shareholder",
        "shareholders",
        "qsa",
        "credential",
        "credentials",
        "password",
        "senha",
        "secret",
        "secrets",
        "email",
        "phone",
        "telefone",
        "celular",
        "whatsapp",
        "contact",
        "contato");

    private static readonly HashSet<string> ForbiddenCompoundIdentifiers = Fields(
        "api_key",
        "access_key",
        "client_secret",
        "auth_token",
        "access_token",
        "personal_contact",
        "personal_email",
        "personal_phone",
        "contato_pessoal",
        "owner_email",
        "owner_phone",
        "contact_person");

    private static readonly Regex FieldPattern = new(
        "^[a-z][a-z0-9_]{0,79}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex EmailPattern = new(
        @"(?<![\w.+-])[\w.+-]+@[\w-]+(?:\.[\w-]+)+(?![\w.-])",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CpfLikePattern = new(
        @"(?<!\d)(\d{3})\.?\s*(\d{3})\.?\s*(\d{3})-?\s*(\d{2})(?!\d)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex BrazilianPhonePattern = new(
        @"(?<!\d)(?:\+?\s*55[\s.-]*)?(?:\(?[1-9][0-9]\)?[\s.-]*)?(?:9[0-9]{4}|[2-9][0-9]{3})[\s.-]?[0-9]{4}(?!\d)",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static readonly Regex SensitiveKeywordPattern = new(
        @"\b(?:cpf|whats(?:app)?|telefone|celular|phone|personal[\s_-]+contact|contato[\s_-]+pessoal|s[oó]cios?|qsa|shareholders?)\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex CredentialTextPattern = new(
        @"(?:password|passwd|senha|api[_-]?key|client[_-]?secret|access[_-]?token|auth[_-]?token|token|bearer)\s*[:=]",
        RegexOptions.CultureInvariant | RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlySet<string> AllowedContentSources => ContentSourceTypes;

    public static bool IsPersistableSource(string? sourceType) =>
        PersistableSourceTypes.Contains(NormalizeIdentifier(sourceType));

    public static bool IsContentSource(string? sourceType) =>
        ContentSourceTypes.Contains(NormalizeIdentifier(sourceType));

    public static bool IsAssertionConfidence(EnrichmentConfidence confidence) =>
        confidence is EnrichmentConfidence.High or EnrichmentConfidence.Medium;

    public static bool IsSafePublicText(string? value) => !ContainsSensitiveText(value);

    public static IReadOnlyList<string> Validate(
        EnrichmentRunRequest request,
        DateTime? validatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var now = NormalizeUtc(validatedAt ?? DateTime.UtcNow);
        var errors = new List<string>();
        if (request.BusinessId == Guid.Empty)
        {
            errors.Add("businessId must be a non-empty UUID.");
        }

        ValidateRequiredText(request.IdempotencyKey, "idempotencyKey", 200, errors);
        ValidateRequiredText(request.Actor, "actor", 120, errors);
        if (ContainsSensitiveText(request.IdempotencyKey) || ContainsSensitiveText(request.Actor))
        {
            errors.Add("idempotencyKey and actor cannot contain personal contact, CPF, or credential data.");
        }

        if (request.InputFingerprint?.Trim().Length > 500)
        {
            errors.Add("inputFingerprint must contain at most 500 characters.");
        }

        if (request.Evidence is null || request.Evidence.Count == 0)
        {
            errors.Add("evidence must contain at least one item.");
            return errors;
        }

        if (request.Evidence.Count > MaximumEvidenceCount)
        {
            errors.Add($"evidence must contain at most {MaximumEvidenceCount} items.");
        }

        for (var index = 0; index < request.Evidence.Count; index++)
        {
            var item = request.Evidence[index];
            if (item is null)
            {
                errors.Add($"evidence[{index}] is required.");
                continue;
            }

            foreach (var error in ValidateEvidence(item, now))
            {
                errors.Add($"evidence[{index}]: {error}");
            }

            if (NormalizeIdentifier(item.SourceType) == ValidatedFixture
                && !string.Equals(
                    item.SourceReference?.Trim(),
                    $"validated-fixture:{request.BusinessId:D}",
                    StringComparison.Ordinal))
            {
                errors.Add($"evidence[{index}]: validated_fixture sourceReference must match businessId.");
            }
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateEvidence(
        EnrichmentFieldEvidence evidence,
        DateTime? validatedAt = null)
    {
        ArgumentNullException.ThrowIfNull(evidence);

        var now = NormalizeUtc(validatedAt ?? DateTime.UtcNow);
        var errors = new List<string>();
        var field = NormalizeIdentifier(evidence.Field);
        var sourceType = NormalizeIdentifier(evidence.SourceType);

        if (!FieldPattern.IsMatch(field))
        {
            errors.Add("field must use lowercase snake_case and contain at most 80 characters.");
        }

        if (IsForbiddenIdentifier(field))
        {
            errors.Add("field contains a prohibited personal, ownership, contact, or credential category.");
        }

        if (!PersistableSourceTypes.Contains(sourceType))
        {
            errors.Add("sourceType is not an allowed persistent enrichment source.");
        }
        else if (!AllowedFieldsBySource[sourceType].Contains(field))
        {
            errors.Add($"field '{field}' is not allowed for sourceType '{sourceType}'.");
        }

        ValidateRequiredText(evidence.SourceReference, "sourceReference", 2_000, errors);
        ValidateRequiredText(evidence.ExtractorVersion, "extractorVersion", 120, errors);
        ValidateOptionalText(evidence.Attribution, "attribution", 200, errors);
        ValidateOptionalText(evidence.AuthorizationReference, "authorizationReference", 500, errors);
        ValidateOptionalText(evidence.LicenseReference, "licenseReference", 500, errors);
        if (sourceType != GooglePlaces && ContainsSensitiveText(evidence.SourceReference))
        {
            errors.Add("sourceReference contains prohibited personal contact, CPF, or credential data.");
        }

        if (ContainsSensitiveText(evidence.Attribution)
            || ContainsSensitiveText(evidence.AuthorizationReference)
            || ContainsSensitiveText(evidence.LicenseReference))
        {
            errors.Add("attribution, authorization, and license references cannot contain personal contact, CPF, or credential data.");
        }

        if (sourceType is not (OpenStreetMap or GooglePlaces)
            && !string.IsNullOrWhiteSpace(evidence.Attribution))
        {
            errors.Add("attribution is accepted only for providers with a canonical required attribution.");
        }

        if (sourceType != ClientAuthorized
            && (!string.IsNullOrWhiteSpace(evidence.AuthorizationReference)
                || evidence.AuthorizedAt is not null))
        {
            errors.Add("authorization metadata is accepted only for client_authorized evidence.");
        }

        if (sourceType is not (ClientAuthorized or OpenStreetMap)
            && !string.IsNullOrWhiteSpace(evidence.LicenseReference))
        {
            errors.Add("licenseReference is not accepted for this sourceType.");
        }

        ValidateDate(evidence.ObservedAt, "observedAt", now, errors);
        if (!Enum.IsDefined(evidence.Confidence))
        {
            errors.Add("confidence must be high, medium, low, or blocked.");
        }

        if (evidence.Value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            errors.Add("value must be a non-null JSON value.");
        }
        else
        {
            var jsonBytes = Encoding.UTF8.GetByteCount(evidence.Value.GetRawText());
            if (jsonBytes > MaximumJsonBytes)
            {
                errors.Add($"value must contain at most {MaximumJsonBytes} UTF-8 bytes.");
            }

            if (sourceType != GooglePlaces && ContainsProhibitedData(evidence.Value))
            {
                errors.Add("value contains prohibited CPF, personal contact, ownership, or credential data.");
            }
        }

        if (sourceType == CnpjOpenData && !IsOfficialCnpjReference(evidence.SourceReference))
        {
            errors.Add("cnpj_open_data requires an official Receita Federal open-data snapshot URL.");
        }

        if (sourceType == OfficialWebsite && !IsPublicHttpUrl(evidence.SourceReference))
        {
            errors.Add("official_website requires a public HTTP or HTTPS sourceReference.");
        }

        if (sourceType == ObservedWebsite)
        {
            if (!IsPublicHttpUrl(evidence.SourceReference))
            {
                errors.Add("observed_website requires a public HTTP or HTTPS sourceReference.");
            }

            if (field != "website"
                || evidence.Value.ValueKind != JsonValueKind.String
                || !AreEquivalentPublicUrls(evidence.SourceReference, evidence.Value.GetString()))
            {
                errors.Add("observed_website may record only the exact reachable website URL.");
            }

            if (evidence.Confidence is not (EnrichmentConfidence.Low or EnrichmentConfidence.Blocked))
            {
                errors.Add("observed_website reachability alone cannot be a medium or high confidence assertion.");
            }
        }

        if (sourceType == ValidatedFixture
            && !IsValidatedFixtureReference(evidence.SourceReference))
        {
            errors.Add("validated_fixture requires a 'validated-fixture:<business-uuid>' sourceReference.");
        }

        if (sourceType == OpenStreetMap)
        {
            if (!IsCanonicalOpenStreetMapReference(evidence.SourceReference))
            {
                errors.Add("openstreetmap requires a canonical node, way, or relation sourceReference.");
            }

            if (!string.Equals(
                    evidence.Attribution?.Trim(),
                    "© OpenStreetMap contributors",
                    StringComparison.Ordinal))
            {
                errors.Add("openstreetmap requires the exact '© OpenStreetMap contributors' attribution.");
            }

            if (!IsOpenStreetMapLicense(evidence.LicenseReference))
            {
                errors.Add("openstreetmap requires the OpenStreetMap copyright/license reference.");
            }
        }

        if (sourceType == ClientAuthorized)
        {
            if (!IsClientAuthorizedReference(evidence.SourceReference))
            {
                errors.Add("client_authorized requires a public URL or client-submission sourceReference.");
            }

            ValidateRequiredText(
                evidence.AuthorizationReference,
                "authorizationReference",
                500,
                errors);
            if (evidence.AuthorizedAt is null)
            {
                errors.Add("authorizedAt is required for client_authorized evidence.");
            }
            else
            {
                ValidateDate(evidence.AuthorizedAt.Value, "authorizedAt", now, errors);
            }
        }

        if (LicensedContentFields.Contains(field))
        {
            if (sourceType != ClientAuthorized)
            {
                errors.Add("assets and reviews may only use client_authorized evidence.");
            }

            ValidateRequiredText(evidence.LicenseReference, "licenseReference", 500, errors);
        }

        if (sourceType == GooglePlaces)
        {
            ValidateGoogleMatchMetadata(field, evidence.Value, errors);
            ValidateGoogleProviderReferences(evidence, errors);
        }

        ValidateFieldValue(field, evidence.Value, errors);
        return errors;
    }

    public static string ComputeContentFingerprint(EnrichmentRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var entries = (request.Evidence ?? Array.Empty<EnrichmentFieldEvidence>())
            .Where(item => item is not null)
            .Select(item => string.Join(
                "\u001f",
                NormalizeIdentifier(item.Field),
                CanonicalFingerprintJson(item.Value),
                NormalizeIdentifier(item.SourceType),
                item.SourceReference?.Trim(),
                NormalizeUtc(item.ObservedAt).ToString("O", CultureInfo.InvariantCulture),
                item.ExtractorVersion?.Trim(),
                ToStorageValue(item.Confidence),
                item.Attribution?.Trim(),
                item.LicenseReference?.Trim(),
                item.AuthorizationReference?.Trim(),
                item.AuthorizedAt is null
                    ? string.Empty
                    : NormalizeUtc(item.AuthorizedAt.Value).ToString("O", CultureInfo.InvariantCulture)))
            .Order(StringComparer.Ordinal);
        var canonical = string.Join(
            "\u001e",
            new[] { request.BusinessId.ToString("D") }.Concat(entries));
        return Sha256(canonical);
    }

    public static string ResolveInputFingerprint(string? suppliedFingerprint, string contentFingerprint)
    {
        if (string.IsNullOrWhiteSpace(suppliedFingerprint))
        {
            return contentFingerprint;
        }

        var candidate = suppliedFingerprint.Trim();
        return candidate.Length == 64 && candidate.All(Uri.IsHexDigit)
            ? candidate.ToLowerInvariant()
            : Sha256(candidate);
    }

    public static string ToStorageValue(EnrichmentConfidence confidence) => confidence switch
    {
        EnrichmentConfidence.High => "high",
        EnrichmentConfidence.Medium => "medium",
        EnrichmentConfidence.Low => "low",
        EnrichmentConfidence.Blocked => "blocked",
        _ => throw new ArgumentOutOfRangeException(nameof(confidence))
    };

    public static EnrichmentConfidence ParseConfidence(string value) => value switch
    {
        "high" => EnrichmentConfidence.High,
        "medium" => EnrichmentConfidence.Medium,
        "low" => EnrichmentConfidence.Low,
        "blocked" => EnrichmentConfidence.Blocked,
        _ => throw new InvalidDataException($"Unknown persisted enrichment confidence '{value}'.")
    };

    internal static EnrichmentFieldEvidence Normalize(EnrichmentFieldEvidence evidence) => evidence with
    {
        Field = NormalizeIdentifier(evidence.Field),
        Value = evidence.Value.Clone(),
        SourceType = NormalizeIdentifier(evidence.SourceType),
        SourceReference = evidence.SourceReference.Trim(),
        ObservedAt = NormalizeUtc(evidence.ObservedAt),
        ExtractorVersion = evidence.ExtractorVersion.Trim(),
        Attribution = NullIfWhiteSpace(evidence.Attribution),
        LicenseReference = NullIfWhiteSpace(evidence.LicenseReference),
        AuthorizationReference = NullIfWhiteSpace(evidence.AuthorizationReference),
        AuthorizedAt = evidence.AuthorizedAt is null ? null : NormalizeUtc(evidence.AuthorizedAt.Value)
    };

    internal static string ComparableJson(string field, JsonElement value) =>
        LicensedContentFields.Contains(field)
            ? CanonicalFingerprintJson(value)
            : CanonicalJson(value, field);

    internal static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static HashSet<string> Fields(params string[] values) =>
        new(values, StringComparer.Ordinal);

    private static void ValidateRequiredText(
        string? value,
        string field,
        int maximumLength,
        ICollection<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{field} is required.");
        }
        else if (value.Trim().Length > maximumLength)
        {
            errors.Add($"{field} must contain at most {maximumLength} characters.");
        }
    }

    private static void ValidateOptionalText(
        string? value,
        string field,
        int maximumLength,
        ICollection<string> errors)
    {
        if (value is not null && value.Trim().Length > maximumLength)
        {
            errors.Add($"{field} must contain at most {maximumLength} characters.");
        }
    }

    private static void ValidateDate(
        DateTime value,
        string field,
        DateTime now,
        ICollection<string> errors)
    {
        if (value == default)
        {
            errors.Add($"{field} is required.");
            return;
        }

        if (NormalizeUtc(value) > now.Add(MaximumClockSkew))
        {
            errors.Add($"{field} cannot be in the future.");
        }
    }

    private static void ValidateGoogleMatchMetadata(
        string field,
        JsonElement value,
        ICollection<string> errors)
    {
        if (field != GooglePlaceMatchField || value.ValueKind != JsonValueKind.Object)
        {
            errors.Add("google_places may persist only a google_place_match metadata object.");
            return;
        }

        var hasPlaceId = false;
        foreach (var property in value.EnumerateObject())
        {
            var propertyName = NormalizeIdentifier(property.Name);
            if (!GoogleMetadataProperties.Contains(propertyName))
            {
                errors.Add($"google_places metadata property '{property.Name}' is not allowed.");
            }

            if (propertyName is "place_id" or "placeid")
            {
                hasPlaceId = property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number
                    && !string.IsNullOrWhiteSpace(property.Value.ToString());
            }

            if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                errors.Add("google_places match metadata must contain scalar values only.");
            }

            ValidateGoogleMetadataValue(propertyName, property.Value, errors);
        }

        if (!hasPlaceId)
        {
            errors.Add("google_places match metadata requires place_id.");
        }
    }

    private static void ValidateGoogleProviderReferences(
        EnrichmentFieldEvidence evidence,
        ICollection<string> errors)
    {
        var placeIds = evidence.Value.ValueKind == JsonValueKind.Object
            ? evidence.Value.EnumerateObject()
                .Where(property => NormalizeIdentifier(property.Name) is "place_id" or "placeid")
                .Where(property => property.Value.ValueKind == JsonValueKind.String)
                .Select(property => property.Value.GetString()?.Trim())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Cast<string>()
                .Distinct(StringComparer.Ordinal)
                .ToArray()
            : Array.Empty<string>();
        if (placeIds.Length != 1
            || !string.Equals(placeIds[0], evidence.SourceReference?.Trim(), StringComparison.Ordinal))
        {
            errors.Add("google_places sourceReference must exactly match the single persisted place_id.");
        }

        if (!string.Equals(evidence.Attribution?.Trim(), "Google Maps", StringComparison.Ordinal))
        {
            errors.Add("google_places requires the exact 'Google Maps' attribution.");
        }

        if (!string.IsNullOrWhiteSpace(evidence.AuthorizationReference)
            || evidence.AuthorizedAt is not null
            || !string.IsNullOrWhiteSpace(evidence.LicenseReference))
        {
            errors.Add("google_places may persist only place ID and match metadata, without authorization or license payloads.");
        }
    }

    private static void ValidateGoogleMetadataValue(
        string property,
        JsonElement value,
        ICollection<string> errors)
    {
        if (property is "place_id" or "placeid")
        {
            var placeId = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            if (string.IsNullOrWhiteSpace(placeId)
                || placeId.Length > 300
                || placeId.Any(character => !char.IsLetterOrDigit(character) && character is not ('-' or '_')))
            {
                errors.Add("google_places place_id must be a safe non-empty identifier.");
            }

            return;
        }

        if (property == "matched")
        {
            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                errors.Add("google_places matched metadata must be boolean.");
            }

            return;
        }

        if (property is "match_score" or "matchscore" or "name_similarity" or "namesimilarity")
        {
            if (!TryGetDecimal(value, out var score) || score < 0 || score > 1)
            {
                errors.Add($"google_places {property} metadata must be between 0 and 1.");
            }

            return;
        }

        if (property is "candidate_count" or "candidatecount")
        {
            if (value.ValueKind != JsonValueKind.Number
                || !value.TryGetInt32(out var count)
                || count is < 0 or > 1000)
            {
                errors.Add("google_places candidate_count metadata must be an integer between 0 and 1000.");
            }

            return;
        }

        if (property is "observed_at" or "observedat")
        {
            if (value.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParse(
                    value.GetString(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out _))
            {
                errors.Add("google_places observed_at metadata must be an ISO-8601 date-time.");
            }

            return;
        }

        if (property is "match_confidence" or "matchconfidence"
            or "identity_confidence" or "identityconfidence")
        {
            var confidence = value.ValueKind == JsonValueKind.String
                ? value.GetString()?.Trim().ToLowerInvariant()
                : null;
            if (confidence is not ("high" or "medium" or "low" or "blocked"))
            {
                errors.Add($"google_places {property} metadata has an invalid confidence.");
            }

            return;
        }

        if (property is "match_status" or "matchstatus" or "match_method" or "matchmethod"
            or "match_version" or "matchversion")
        {
            var text = value.ValueKind == JsonValueKind.String ? value.GetString()?.Trim() : null;
            if (string.IsNullOrWhiteSpace(text)
                || text.Length > 120
                || text.Any(character =>
                    !char.IsLetterOrDigit(character) && character is not ('-' or '_' or '.' or '/')))
            {
                errors.Add($"google_places {property} metadata must be a short machine-readable value.");
            }
        }
    }

    private static void ValidateFieldValue(
        string field,
        JsonElement value,
        ICollection<string> errors)
    {
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return;
        }

        if (field == "website")
        {
            if (value.ValueKind != JsonValueKind.String || !IsPublicHttpUrl(value.GetString()))
            {
                errors.Add("website must be a public HTTP or HTTPS URL.");
            }

            return;
        }

        if (field is "latitude" or "longitude")
        {
            if (!TryGetDecimal(value, out var coordinate)
                || (field == "latitude" && (coordinate < -90 || coordinate > 90))
                || (field == "longitude" && (coordinate < -180 || coordinate > 180)))
            {
                errors.Add($"{field} must be a valid geographic coordinate.");
            }

            return;
        }

        if (field == "services")
        {
            if (value.ValueKind == JsonValueKind.String)
            {
                if (string.IsNullOrWhiteSpace(value.GetString()))
                {
                    errors.Add("services cannot be blank.");
                }
            }
            else if (value.ValueKind != JsonValueKind.Array
                || value.GetArrayLength() == 0
                || value.EnumerateArray().Any(item =>
                    item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString())))
            {
                errors.Add("services must be a non-empty string or an array of non-empty strings.");
            }

            return;
        }

        if (field == GooglePlaceMatchField || LicensedContentFields.Contains(field))
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
        {
            errors.Add($"{field} must be a non-empty JSON string.");
        }
    }

    private static bool ContainsProhibitedData(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in value.EnumerateObject())
                {
                    if (IsForbiddenIdentifier(NormalizeIdentifier(property.Name))
                        || ContainsProhibitedData(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                return value.EnumerateArray().Any(ContainsProhibitedData);
            case JsonValueKind.String:
                var text = value.GetString() ?? string.Empty;
                return ContainsSensitiveText(text);
            case JsonValueKind.Number:
                var raw = value.GetRawText();
                return CpfLikePattern.IsMatch(raw) || BrazilianPhonePattern.IsMatch(raw);
            default:
                return false;
        }
    }

    private static bool ContainsSensitiveText(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && (EmailPattern.IsMatch(value)
            || CredentialTextPattern.IsMatch(value)
            || CpfLikePattern.IsMatch(value)
            || BrazilianPhonePattern.IsMatch(value)
            || SensitiveKeywordPattern.IsMatch(value));

    private static bool IsForbiddenIdentifier(string identifier)
    {
        if (ForbiddenCompoundIdentifiers.Contains(identifier))
        {
            return true;
        }

        return identifier
            .Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Any(ForbiddenTokens.Contains);
    }

    private static bool IsOfficialCnpjReference(string? value)
    {
        if (!TryGetSafeUri(value, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "arquivos.receitafederal.gov.br", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query))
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

    private static bool IsCanonicalOpenStreetMapReference(string? value)
    {
        if (!TryGetSafeUri(value, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || !string.Equals(uri.Host, "www.openstreetmap.org", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.Query))
        {
            return false;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 2
            && parts[0] is "node" or "way" or "relation"
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            && id > 0;
    }

    private static bool IsOpenStreetMapLicense(string? value)
    {
        if (!TryGetSafeUri(value, out var uri))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttps
            && string.Equals(uri.Host, "www.openstreetmap.org", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.TrimEnd('/') == "/copyright"
            && string.IsNullOrEmpty(uri.Query);
    }

    private static bool IsValidatedFixtureReference(string? value) =>
        value is not null
        && value.StartsWith("validated-fixture:", StringComparison.Ordinal)
        && Guid.TryParseExact(value["validated-fixture:".Length..], "D", out _);

    private static bool IsClientAuthorizedReference(string? value) =>
        IsPublicHttpUrl(value)
        || (TryGetSafeUri(value, out var uri)
            && string.Equals(uri.Scheme, "client-submission", StringComparison.OrdinalIgnoreCase));

    private static bool AreEquivalentPublicUrls(string? left, string? right)
    {
        if (!IsPublicHttpUrl(left)
            || !IsPublicHttpUrl(right)
            || !Uri.TryCreate(left?.Trim(), UriKind.Absolute, out var leftUri)
            || !Uri.TryCreate(right?.Trim(), UriKind.Absolute, out var rightUri))
        {
            return false;
        }

        return string.Equals(
            leftUri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped).TrimEnd('/'),
            rightUri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped).TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPublicHttpUrl(string? value) =>
        TryGetSafeUri(value, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Contains('.')
        && !string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
        && !System.Net.IPAddress.TryParse(uri.Host, out _)
        && !HasCredentialQuery(uri);

    private static bool HasCredentialQuery(Uri uri)
    {
        try
        {
            return CredentialTextPattern.IsMatch(Uri.UnescapeDataString(uri.Query));
        }
        catch (UriFormatException)
        {
            return true;
        }
    }

    private static bool TryGetSafeUri(string? value, out Uri uri)
    {
        if (Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var parsed)
            && parsed.IsDefaultPort
            && string.IsNullOrEmpty(parsed.UserInfo)
            && string.IsNullOrEmpty(parsed.Fragment))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    private static bool TryGetDecimal(JsonElement value, out decimal result)
    {
        result = 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetDecimal(out result),
            JsonValueKind.String => decimal.TryParse(
                value.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out result),
            _ => false
        };
    }

    private static string CanonicalJson(JsonElement value, string field)
    {
        if (field == "website" && value.ValueKind == JsonValueKind.String
            && Uri.TryCreate(value.GetString(), UriKind.Absolute, out var website))
        {
            var builder = new UriBuilder(website)
            {
                Scheme = website.Scheme.ToLowerInvariant(),
                Host = website.IdnHost.ToLowerInvariant()
            };
            if (builder.Uri.IsDefaultPort)
            {
                builder.Port = -1;
            }

            return JsonSerializer.Serialize(builder.Uri.ToString().TrimEnd('/'));
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteCanonical(writer, value, normalizeStrings: true, sortArrays: true);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string CanonicalFingerprintJson(JsonElement value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteCanonical(writer, value, normalizeStrings: false, sortArrays: false);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteCanonical(
        Utf8JsonWriter writer,
        JsonElement value,
        bool normalizeStrings,
        bool sortArrays)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value, normalizeStrings, sortArrays);
                }

                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                var items = value.EnumerateArray().ToArray();
                if (sortArrays)
                {
                    items = items
                        .OrderBy(
                            item => CanonicalSortKey(item, normalizeStrings),
                            StringComparer.Ordinal)
                        .ToArray();
                }

                foreach (var item in items)
                {
                    WriteCanonical(writer, item, normalizeStrings, sortArrays);
                }

                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(normalizeStrings
                    ? NormalizeText(value.GetString() ?? string.Empty)
                    : value.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(value.GetRawText());
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            case JsonValueKind.Null:
                writer.WriteNullValue();
                break;
            default:
                throw new InvalidDataException("Undefined JSON cannot be canonicalized.");
        }
    }

    private static string CanonicalSortKey(JsonElement value, bool normalizeStrings)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteCanonical(writer, value, normalizeStrings, sortArrays: true);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string NormalizeText(string value)
    {
        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        var lastWasSpace = false;
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                builder.Append(' ');
                lastWasSpace = true;
            }
        }

        return builder.ToString().Trim();
    }

    private static string NormalizeIdentifier(string? value)
    {
        var decomposed = (value ?? string.Empty).Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        var lastWasSeparator = false;
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToLowerInvariant(character));
                lastWasSeparator = false;
            }
            else if (!lastWasSeparator && builder.Length > 0)
            {
                builder.Append('_');
                lastWasSeparator = true;
            }
        }

        return builder.ToString().Trim('_');
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Sha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

public static class EnrichmentComposer
{
    public const string ComposerVersion = "trusted-enrichment-composer/1.0";

    public static EnrichmentComposition Compose(
        EnrichmentRunRequest request,
        DateTime? generatedAt = null)
    {
        var now = EnrichmentPolicy.NormalizeUtc(generatedAt ?? DateTime.UtcNow);
        var errors = EnrichmentPolicy.Validate(request, now);
        if (errors.Count > 0)
        {
            throw new EnrichmentValidationException(errors);
        }

        var evidence = request.Evidence
            .Select(EnrichmentPolicy.Normalize)
            .Select(item => new EnrichmentEvidenceRecord(
                Guid.NewGuid(),
                item.Field,
                item.Value,
                item.SourceType,
                item.SourceReference,
                item.ObservedAt,
                item.ExtractorVersion,
                item.Confidence,
                item.Attribution,
                item.LicenseReference,
                item.AuthorizationReference,
                item.AuthorizedAt))
            .ToArray();
        var fields = new List<EnrichedField>();
        var conflicts = new List<string>();

        foreach (var group in evidence
                     .Where(item => item.SourceType != EnrichmentPolicy.GooglePlaces)
                     .GroupBy(item => item.Field, StringComparer.Ordinal)
                     .OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            var candidates = group
                .GroupBy(
                    item => EnrichmentPolicy.ComparableJson(group.Key, item.Value),
                    StringComparer.Ordinal)
                .ToArray();
            var hasConflict = candidates.Length > 1;
            var confidence = hasConflict
                ? EnrichmentConfidence.Blocked
                : ResolveConfidence(group);
            var isAssertion = !hasConflict && EnrichmentPolicy.IsAssertionConfidence(confidence);
            var value = isAssertion ? candidates[0].First().Value.Clone() : (JsonElement?)null;
            var decision = hasConflict
                ? "conflicting_values_blocked"
                : confidence switch
                {
                    EnrichmentConfidence.High => "trusted_value_asserted_high",
                    EnrichmentConfidence.Medium => "trusted_value_asserted_medium",
                    EnrichmentConfidence.Low => "low_confidence_candidate_omitted",
                    _ => "blocked_candidate_omitted"
                };
            if (hasConflict)
            {
                conflicts.Add($"Field '{group.Key}' has conflicting trusted-source values and was omitted.");
            }

            fields.Add(new EnrichedField(
                group.Key,
                value,
                confidence,
                isAssertion,
                hasConflict,
                decision,
                group.Select(ToProvenance).ToArray()));
        }

        var draft = BuildDraft(fields, conflicts);
        return new EnrichmentComposition(
            EnrichmentPolicy.PolicyVersion,
            ComposerVersion,
            now,
            EnrichmentPolicy.ComputeContentFingerprint(request),
            evidence,
            fields,
            conflicts,
            draft);
    }

    private static EnrichmentConfidence ResolveConfidence(IEnumerable<EnrichmentEvidenceRecord> evidence)
    {
        var items = evidence.ToArray();
        if (items.Any(item => item.Confidence == EnrichmentConfidence.High))
        {
            return EnrichmentConfidence.High;
        }

        var mediumSources = items
            .Where(item => item.Confidence == EnrichmentConfidence.Medium)
            .Select(item => item.SourceType)
            .Distinct(StringComparer.Ordinal)
            .Count();
        if (mediumSources >= 2)
        {
            return EnrichmentConfidence.High;
        }

        if (mediumSources == 1)
        {
            return EnrichmentConfidence.Medium;
        }

        return items.Any(item => item.Confidence == EnrichmentConfidence.Low)
            ? EnrichmentConfidence.Low
            : EnrichmentConfidence.Blocked;
    }

    private static EnrichmentFieldProvenance ToProvenance(EnrichmentEvidenceRecord evidence) => new(
        evidence.Id,
        evidence.SourceType,
        evidence.SourceReference,
        evidence.ObservedAt,
        evidence.ExtractorVersion,
        evidence.Attribution,
        evidence.LicenseReference,
        evidence.AuthorizationReference,
        evidence.AuthorizedAt);

    private static EnrichedPreviewDraft BuildDraft(
        IReadOnlyList<EnrichedField> fields,
        IReadOnlyList<string> conflicts)
    {
        var assertions = fields
            .Where(item => item.IsAssertion && item.Value is not null)
            .ToDictionary(
                item => item.Field,
                item => item.Value!.Value.Clone(),
                StringComparer.Ordinal);
        var businessName = StringAssertion(assertions, "business_name");
        var segment = StringAssertion(assertions, "segment");
        var website = StringAssertion(assertions, "website");
        var location = StringAssertion(assertions, "location");
        if (location is null)
        {
            var city = StringAssertion(assertions, "city");
            var state = StringAssertion(assertions, "state");
            location = city is null ? null : state is null ? city : $"{city}, {state}";
        }

        var services = StringListAssertion(assertions, "services");
        var omitted = new HashSet<string>(StringComparer.Ordinal)
        {
            "personal_contacts_not_collected"
        };
        foreach (var field in fields.Where(item => !item.IsAssertion))
        {
            omitted.Add($"{field.Field}_not_asserted");
        }

        if (businessName is null) omitted.Add("business_name_not_confirmed");
        if (segment is null) omitted.Add("segment_not_confirmed");
        if (location is null) omitted.Add("location_not_confirmed");
        if (website is null) omitted.Add("website_not_confirmed");
        if (services.Count == 0) omitted.Add("services_not_confirmed");
        if (!assertions.Keys.Any(EnrichmentPolicyFieldIsAsset)) omitted.Add("assets_not_authorized");
        if (!assertions.Keys.Any(EnrichmentPolicyFieldIsReview)) omitted.Add("reviews_not_authorized");

        return new EnrichedPreviewDraft(
            businessName,
            segment,
            location,
            website,
            businessName is null
                ? "Uma presença digital mais clara"
                : $"Uma presença digital mais clara para {businessName}",
            "Rascunho baseado somente em informações autorizadas ou públicas com proveniência registrada.",
            services,
            omitted.Order(StringComparer.Ordinal).ToArray(),
            businessName is not null && segment is not null && conflicts.Count == 0,
            assertions);
    }

    private static bool EnrichmentPolicyFieldIsAsset(string field) =>
        field is "assets" or "photos" or "images" or "logo";

    private static bool EnrichmentPolicyFieldIsReview(string field) =>
        field is "reviews" or "testimonials";

    private static string? StringAssertion(
        IReadOnlyDictionary<string, JsonElement> assertions,
        string field) =>
        assertions.TryGetValue(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;

    private static IReadOnlyList<string> StringListAssertion(
        IReadOnlyDictionary<string, JsonElement> assertions,
        string field)
    {
        if (!assertions.TryGetValue(field, out var value))
        {
            return Array.Empty<string>();
        }

        var values = value.ValueKind switch
        {
            JsonValueKind.Array => value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString()),
            JsonValueKind.String => new[] { value.GetString() },
            _ => Array.Empty<string?>()
        };
        return values
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToArray();
    }
}

public static class EnrichmentRepository
{
    private const string CompleteStatus = "complete";
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static async Task<EnrichmentRunResult> RunAsync(
        IConfiguration configuration,
        EnrichmentRunRequest request,
        CancellationToken cancellationToken)
    {
        var composition = EnrichmentComposer.Compose(request);
        var inputFingerprint = EnrichmentPolicy.ResolveInputFingerprint(
            request.InputFingerprint,
            composition.ContentFingerprint);

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await EnsureBusinessCanBeEnrichedAsync(
            connection,
            transaction,
            request,
            cancellationToken);

        var existing = await FindMatchingRunAsync(
            connection,
            transaction,
            request.BusinessId,
            request.IdempotencyKey.Trim(),
            inputFingerprint,
            composition.ContentFingerprint,
            cancellationToken);
        if (existing is not null)
        {
            await transaction.CommitAsync(cancellationToken);
            return await ReadRunAsync(
                connection,
                transaction: null,
                existing.RunId,
                wasReused: true,
                cancellationToken);
        }

        var runId = Guid.NewGuid();
        var inserted = await InsertRunAsync(
            connection,
            transaction,
            runId,
            request,
            inputFingerprint,
            composition,
            cancellationToken);
        if (!inserted)
        {
            existing = await FindMatchingRunAsync(
                connection,
                transaction,
                request.BusinessId,
                request.IdempotencyKey.Trim(),
                inputFingerprint,
                composition.ContentFingerprint,
                cancellationToken);
            if (existing is null)
            {
                throw new InvalidOperationException("A concurrent enrichment run could not be recovered.");
            }

            await transaction.CommitAsync(cancellationToken);
            return await ReadRunAsync(
                connection,
                transaction: null,
                existing.RunId,
                wasReused: true,
                cancellationToken);
        }

        await InsertEvidenceAsync(
            connection,
            transaction,
            runId,
            request.BusinessId,
            composition.Evidence,
            cancellationToken);
        await InsertResolvedFieldsAsync(
            connection,
            transaction,
            runId,
            request.BusinessId,
            composition.Fields,
            cancellationToken);
        await InsertAuditAsync(
            connection,
            transaction,
            runId,
            request,
            inputFingerprint,
            composition,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await ReadRunAsync(
            connection,
            transaction: null,
            runId,
            wasReused: false,
            cancellationToken);
    }

    public static async Task<EnrichmentRunResult?> GetLatestCompleteDraftAsync(
        IConfiguration configuration,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT id
            FROM enrichment_runs
            WHERE business_id = @businessId
              AND status = 'complete'
            ORDER BY completed_at DESC, id DESC
            LIMIT 1;
            """,
            connection);
        command.Parameters.AddWithValue("businessId", businessId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is not Guid runId)
        {
            return null;
        }

        return await ReadRunAsync(
            connection,
            transaction: null,
            runId,
            wasReused: true,
            cancellationToken);
    }

    public static async Task<EnrichmentRunResult?> GetByRunIdAsync(
        IConfiguration configuration,
        Guid runId,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        if (!await RunExistsAsync(connection, runId, cancellationToken))
        {
            return null;
        }

        return await ReadRunAsync(
            connection,
            transaction: null,
            runId,
            wasReused: true,
            cancellationToken);
    }

    private static async Task EnsureBusinessCanBeEnrichedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        EnrichmentRunRequest request,
        CancellationToken cancellationToken)
    {
        string status;
        bool isFictitious;
        bool hasManualValidatedSource;
        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business.status,
                business.is_fictitious,
                EXISTS (
                    SELECT 1
                    FROM data_sources source
                    WHERE source.business_id = business.id
                      AND source.source_type = @manualValidatedSource
                )
            FROM businesses business
            WHERE business.id = @businessId
            FOR KEY SHARE;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", request.BusinessId);
            command.Parameters.AddWithValue("manualValidatedSource", BusinessImportPolicy.ManualValidated);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new KeyNotFoundException($"Business {request.BusinessId} was not found.");
            }

            status = reader.GetString(0);
            isFictitious = reader.GetBoolean(1);
            hasManualValidatedSource = reader.GetBoolean(2);
        }

        if (string.Equals(status, "blocked", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Business {request.BusinessId} is blocked and cannot be enriched.");
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            connection,
            transaction,
            request.BusinessId,
            cancellationToken))
        {
            throw new InvalidOperationException(
                $"Business {request.BusinessId} has a refused or removed commercial path and cannot be enriched.");
        }

        var usesValidatedFixture = request.Evidence.Any(item =>
            string.Equals(
                item.SourceType?.Trim(),
                EnrichmentPolicy.ValidatedFixture,
                StringComparison.OrdinalIgnoreCase));
        if (usesValidatedFixture && (!isFictitious || !hasManualValidatedSource))
        {
            throw new InvalidOperationException(
                "validated_fixture evidence requires a fictitious business imported from an explicit manual_validated source.");
        }
    }

    private static async Task<RunHeader?> FindMatchingRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string idempotencyKey,
        string inputFingerprint,
        string contentFingerprint,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, idempotency_key, input_fingerprint, content_fingerprint
            FROM enrichment_runs
            WHERE business_id = @businessId
              AND (
                idempotency_key = @idempotencyKey
                OR input_fingerprint = @inputFingerprint
                OR content_fingerprint = @contentFingerprint
              )
            ORDER BY completed_at DESC, id DESC;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("idempotencyKey", idempotencyKey);
        command.Parameters.AddWithValue("inputFingerprint", inputFingerprint);
        command.Parameters.AddWithValue("contentFingerprint", contentFingerprint);

        var matches = new List<RunHeader>();
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                matches.Add(new RunHeader(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3)));
            }
        }

        if (matches.Count == 0)
        {
            return null;
        }

        if (matches.Any(item =>
                (item.IdempotencyKey == idempotencyKey || item.InputFingerprint == inputFingerprint)
                && item.ContentFingerprint != contentFingerprint))
        {
            throw new EnrichmentIdempotencyConflictException(businessId, idempotencyKey);
        }

        return matches.FirstOrDefault(item => item.ContentFingerprint == contentFingerprint)
            ?? throw new EnrichmentIdempotencyConflictException(businessId, idempotencyKey);
    }

    private static async Task<bool> InsertRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid runId,
        EnrichmentRunRequest request,
        string inputFingerprint,
        EnrichmentComposition composition,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO enrichment_runs (
                id,
                business_id,
                idempotency_key,
                input_fingerprint,
                content_fingerprint,
                policy_version,
                composer_version,
                status,
                actor,
                draft,
                conflicts,
                completed_at
            )
            VALUES (
                @id,
                @businessId,
                @idempotencyKey,
                @inputFingerprint,
                @contentFingerprint,
                @policyVersion,
                @composerVersion,
                'complete',
                @actor,
                @draft,
                @conflicts,
                @completedAt
            )
            ON CONFLICT DO NOTHING
            RETURNING id;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", runId);
        command.Parameters.AddWithValue("businessId", request.BusinessId);
        command.Parameters.AddWithValue("idempotencyKey", request.IdempotencyKey.Trim());
        command.Parameters.AddWithValue("inputFingerprint", inputFingerprint);
        command.Parameters.AddWithValue("contentFingerprint", composition.ContentFingerprint);
        command.Parameters.AddWithValue("policyVersion", composition.PolicyVersion);
        command.Parameters.AddWithValue("composerVersion", composition.ComposerVersion);
        command.Parameters.AddWithValue("actor", request.Actor.Trim());
        AddJsonParameter(command, "draft", JsonSerializer.Serialize(composition.Draft, JsonOptions));
        AddJsonParameter(command, "conflicts", JsonSerializer.Serialize(composition.Conflicts, JsonOptions));
        command.Parameters.AddWithValue("completedAt", composition.GeneratedAt);
        return await command.ExecuteScalarAsync(cancellationToken) is Guid;
    }

    private static async Task InsertEvidenceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid runId,
        Guid businessId,
        IReadOnlyList<EnrichmentEvidenceRecord> evidence,
        CancellationToken cancellationToken)
    {
        foreach (var item in evidence)
        {
            await using var command = new NpgsqlCommand(
                """
                INSERT INTO enrichment_evidence (
                    id,
                    run_id,
                    business_id,
                    field_key,
                    value,
                    source_type,
                    source_reference,
                    observed_at,
                    extractor_version,
                    confidence,
                    attribution,
                    license_reference,
                    authorization_reference,
                    authorized_at
                )
                VALUES (
                    @id,
                    @runId,
                    @businessId,
                    @field,
                    @value,
                    @sourceType,
                    @sourceReference,
                    @observedAt,
                    @extractorVersion,
                    @confidence,
                    @attribution,
                    @licenseReference,
                    @authorizationReference,
                    @authorizedAt
                );
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("id", item.Id);
            command.Parameters.AddWithValue("runId", runId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("field", item.Field);
            AddJsonParameter(command, "value", item.Value.GetRawText());
            command.Parameters.AddWithValue("sourceType", item.SourceType);
            command.Parameters.AddWithValue("sourceReference", item.SourceReference);
            command.Parameters.AddWithValue("observedAt", item.ObservedAt);
            command.Parameters.AddWithValue("extractorVersion", item.ExtractorVersion);
            command.Parameters.AddWithValue("confidence", EnrichmentPolicy.ToStorageValue(item.Confidence));
            command.Parameters.AddWithValue("attribution", ToDbValue(item.Attribution));
            command.Parameters.AddWithValue("licenseReference", ToDbValue(item.LicenseReference));
            command.Parameters.AddWithValue("authorizationReference", ToDbValue(item.AuthorizationReference));
            command.Parameters.AddWithValue("authorizedAt", item.AuthorizedAt is null
                ? DBNull.Value
                : item.AuthorizedAt.Value);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task InsertResolvedFieldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid runId,
        Guid businessId,
        IReadOnlyList<EnrichedField> fields,
        CancellationToken cancellationToken)
    {
        foreach (var field in fields)
        {
            var resolvedFieldId = Guid.NewGuid();
            await using (var command = new NpgsqlCommand(
                """
                INSERT INTO enrichment_resolved_fields (
                    id,
                    run_id,
                    business_id,
                    field_key,
                    value,
                    confidence,
                    is_assertion,
                    has_conflict,
                    decision
                )
                VALUES (
                    @id,
                    @runId,
                    @businessId,
                    @field,
                    @value,
                    @confidence,
                    @isAssertion,
                    @hasConflict,
                    @decision
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("id", resolvedFieldId);
                command.Parameters.AddWithValue("runId", runId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("field", field.Field);
                AddNullableJsonParameter(command, "value", field.Value?.GetRawText());
                command.Parameters.AddWithValue("confidence", EnrichmentPolicy.ToStorageValue(field.Confidence));
                command.Parameters.AddWithValue("isAssertion", field.IsAssertion);
                command.Parameters.AddWithValue("hasConflict", field.HasConflict);
                command.Parameters.AddWithValue("decision", field.Decision);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var provenance in field.Provenance)
            {
                await using var command = new NpgsqlCommand(
                    """
                    INSERT INTO enrichment_field_provenance (
                        resolved_field_id,
                        evidence_id,
                        run_id,
                        business_id,
                        field_key
                    )
                    VALUES (@resolvedFieldId, @evidenceId, @runId, @businessId, @field);
                    """,
                    connection,
                    transaction);
                command.Parameters.AddWithValue("resolvedFieldId", resolvedFieldId);
                command.Parameters.AddWithValue("evidenceId", provenance.EvidenceId);
                command.Parameters.AddWithValue("runId", runId);
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("field", field.Field);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }

    private static async Task InsertAuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid runId,
        EnrichmentRunRequest request,
        string inputFingerprint,
        EnrichmentComposition composition,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'trusted_preview_enrichment_completed',
                @actor,
                jsonb_build_object(
                    'run_id', @runId,
                    'idempotency_key', @idempotencyKey,
                    'input_fingerprint', @inputFingerprint,
                    'content_fingerprint', @contentFingerprint,
                    'policy_version', @policyVersion,
                    'composer_version', @composerVersion,
                    'evidence_count', @evidenceCount,
                    'assertion_count', @assertionCount,
                    'conflict_count', @conflictCount
                )
            );
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("businessId", request.BusinessId);
        command.Parameters.AddWithValue("actor", request.Actor.Trim());
        command.Parameters.AddWithValue("runId", runId);
        command.Parameters.AddWithValue("idempotencyKey", request.IdempotencyKey.Trim());
        command.Parameters.AddWithValue("inputFingerprint", inputFingerprint);
        command.Parameters.AddWithValue("contentFingerprint", composition.ContentFingerprint);
        command.Parameters.AddWithValue("policyVersion", composition.PolicyVersion);
        command.Parameters.AddWithValue("composerVersion", composition.ComposerVersion);
        command.Parameters.AddWithValue("evidenceCount", composition.Evidence.Count);
        command.Parameters.AddWithValue("assertionCount", composition.Fields.Count(item => item.IsAssertion));
        command.Parameters.AddWithValue("conflictCount", composition.Conflicts.Count);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<EnrichmentRunResult> ReadRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid runId,
        bool wasReused,
        CancellationToken cancellationToken)
    {
        RunRecord run;
        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business_id,
                idempotency_key,
                input_fingerprint,
                content_fingerprint,
                status,
                actor,
                completed_at,
                draft::text,
                conflicts::text
            FROM enrichment_runs
            WHERE id = @runId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("runId", runId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new KeyNotFoundException($"Enrichment run {runId} was not found.");
            }

            run = new RunRecord(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetDateTime(6),
                JsonSerializer.Deserialize<EnrichedPreviewDraft>(reader.GetString(7), JsonOptions)
                    ?? throw new InvalidDataException($"Enrichment run {runId} has no readable draft."),
                JsonSerializer.Deserialize<IReadOnlyList<string>>(reader.GetString(8), JsonOptions)
                    ?? Array.Empty<string>());
        }

        var evidence = await ReadEvidenceAsync(connection, transaction, runId, cancellationToken);
        var fields = await ReadFieldsAsync(connection, transaction, runId, evidence, cancellationToken);
        return new EnrichmentRunResult(
            runId,
            run.BusinessId,
            run.IdempotencyKey,
            run.InputFingerprint,
            run.ContentFingerprint,
            run.Status,
            run.Actor,
            run.CompletedAt,
            wasReused,
            evidence,
            fields,
            run.Conflicts,
            run.Draft);
    }

    private static async Task<IReadOnlyList<EnrichmentEvidenceRecord>> ReadEvidenceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid runId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT
                id,
                field_key,
                value::text,
                source_type,
                source_reference,
                observed_at,
                extractor_version,
                confidence,
                attribution,
                license_reference,
                authorization_reference,
                authorized_at
            FROM enrichment_evidence
            WHERE run_id = @runId
            ORDER BY field_key, observed_at, id;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("runId", runId);
        var results = new List<EnrichmentEvidenceRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new EnrichmentEvidenceRecord(
                reader.GetGuid(0),
                reader.GetString(1),
                ParseJson(reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetDateTime(5),
                reader.GetString(6),
                EnrichmentPolicy.ParseConfidence(reader.GetString(7)),
                GetNullableString(reader, 8),
                GetNullableString(reader, 9),
                GetNullableString(reader, 10),
                reader.IsDBNull(11) ? null : reader.GetDateTime(11)));
        }

        return results;
    }

    private static async Task<IReadOnlyList<EnrichedField>> ReadFieldsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid runId,
        IReadOnlyList<EnrichmentEvidenceRecord> evidence,
        CancellationToken cancellationToken)
    {
        var evidenceById = evidence.ToDictionary(item => item.Id);
        var fields = new List<ResolvedFieldRecord>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, field_key, value::text, confidence, is_assertion, has_conflict, decision
            FROM enrichment_resolved_fields
            WHERE run_id = @runId
            ORDER BY field_key;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("runId", runId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                fields.Add(new ResolvedFieldRecord(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : ParseJson(reader.GetString(2)),
                    EnrichmentPolicy.ParseConfidence(reader.GetString(3)),
                    reader.GetBoolean(4),
                    reader.GetBoolean(5),
                    reader.GetString(6)));
            }
        }

        var provenance = fields.ToDictionary(item => item.Id, _ => new List<EnrichmentFieldProvenance>());
        await using (var command = new NpgsqlCommand(
            """
            SELECT provenance.resolved_field_id, provenance.evidence_id
            FROM enrichment_field_provenance provenance
            INNER JOIN enrichment_resolved_fields field ON field.id = provenance.resolved_field_id
            WHERE field.run_id = @runId
            ORDER BY provenance.resolved_field_id, provenance.evidence_id;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("runId", runId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var resolvedFieldId = reader.GetGuid(0);
                var evidenceId = reader.GetGuid(1);
                var item = evidenceById[evidenceId];
                provenance[resolvedFieldId].Add(new EnrichmentFieldProvenance(
                    item.Id,
                    item.SourceType,
                    item.SourceReference,
                    item.ObservedAt,
                    item.ExtractorVersion,
                    item.Attribution,
                    item.LicenseReference,
                    item.AuthorizationReference,
                    item.AuthorizedAt));
            }
        }

        return fields.Select(item => new EnrichedField(
                item.Field,
                item.Value,
                item.Confidence,
                item.IsAssertion,
                item.HasConflict,
                item.Decision,
                provenance[item.Id]))
            .ToArray();
    }

    private static async Task<bool> RunExistsAsync(
        NpgsqlConnection connection,
        Guid runId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM enrichment_runs WHERE id = @runId);",
            connection);
        command.Parameters.AddWithValue("runId", runId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private static JsonElement ParseJson(string value)
    {
        using var document = JsonDocument.Parse(value);
        return document.RootElement.Clone();
    }

    private static string? GetNullableString(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static object ToDbValue(string? value) =>
        string.IsNullOrWhiteSpace(value) ? DBNull.Value : value.Trim();

    private static void AddJsonParameter(NpgsqlCommand command, string name, string json)
    {
        var parameter = command.Parameters.Add(name, NpgsqlDbType.Jsonb);
        parameter.Value = json;
    }

    private static void AddNullableJsonParameter(NpgsqlCommand command, string name, string? json)
    {
        var parameter = command.Parameters.Add(name, NpgsqlDbType.Jsonb);
        parameter.Value = json is null ? DBNull.Value : json;
    }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return options;
    }

    private sealed record RunHeader(
        Guid RunId,
        string IdempotencyKey,
        string InputFingerprint,
        string ContentFingerprint);

    private sealed record RunRecord(
        Guid BusinessId,
        string IdempotencyKey,
        string InputFingerprint,
        string ContentFingerprint,
        string Status,
        string Actor,
        DateTime CompletedAt,
        EnrichedPreviewDraft Draft,
        IReadOnlyList<string> Conflicts);

    private sealed record ResolvedFieldRecord(
        Guid Id,
        string Field,
        JsonElement? Value,
        EnrichmentConfidence Confidence,
        bool IsAssertion,
        bool HasConflict,
        string Decision);
}
