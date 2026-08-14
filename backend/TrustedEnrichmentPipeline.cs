using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;

public sealed record RunBusinessEnrichmentRequest(
    string IdempotencyKey,
    IReadOnlyList<EnrichmentFieldEvidence> Evidence,
    string? InputFingerprint = null);

public sealed record RunAutomaticEnrichmentRequest(
    string IdempotencyKey,
    bool IncludeGooglePlaces = true);

public sealed record LatestBusinessEnrichmentResponse(
    Guid BusinessId,
    string BusinessName,
    EnrichmentRunResult? LatestRun);

public static class TrustedEnrichmentPipeline
{
    private const string ExtractorVersion = "vitrineflow-trusted-orchestrator/1.0";

    public static async Task<IResult> RunSuppliedAsync(
        IConfiguration configuration,
        HttpContext httpContext,
        Guid businessId,
        RunBusinessEnrichmentRequest request,
        CancellationToken cancellationToken)
    {
        var runRequest = new EnrichmentRunRequest(
            businessId,
            request.IdempotencyKey,
            request.Evidence,
            ResolveActor(httpContext, configuration),
            request.InputFingerprint);
        return await RunAndComposeAsync(configuration, runRequest, cancellationToken);
    }

    public static async Task<IResult> RunAutomaticAsync(
        IConfiguration configuration,
        GooglePlacesClient googlePlacesClient,
        HttpContext httpContext,
        Guid businessId,
        RunAutomaticEnrichmentRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.IdempotencyKey)
            || request.IdempotencyKey.Trim().Length > 200
            || !EnrichmentPolicy.IsSafePublicText(request.IdempotencyKey))
        {
            return Results.BadRequest(new ApiError(
                "idempotency_key_required",
                "A safe stable idempotency key of at most 200 characters is required for automatic enrichment.",
                ["Reuse the same key when retrying the same source snapshot and provider selection."]));
        }

        var idempotencyKey = request.IdempotencyKey.Trim();
        var inputFingerprint = ComputeAutomaticRequestFingerprint(
            businessId,
            idempotencyKey,
            request.IncludeGooglePlaces);

        await using var gateConnection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var gateTransaction = await gateConnection.BeginTransactionAsync(cancellationToken);
        await AcquireAutomaticRunGateAsync(
            gateConnection,
            gateTransaction,
            businessId,
            idempotencyKey,
            cancellationToken);

        BusinessEnrichmentSource source;
        try
        {
            source = await ReadSourceAsync(
                gateConnection,
                gateTransaction,
                businessId,
                cancellationToken);
        }
        catch (KeyNotFoundException exception)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No business was found for the provided id.",
                [exception.Message]));
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            gateConnection,
            gateTransaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            gateConnection,
            gateTransaction,
            businessId,
            cancellationToken))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        if (!EnrichmentPolicy.IsSafePublicText(source.DisplayName)
            || !EnrichmentPolicy.IsSafePublicText(source.City)
            || !EnrichmentPolicy.IsSafePublicText(source.State))
        {
            return Results.Conflict(new ApiError(
                "unsafe_business_identity",
                "Stored business identity cannot be sent to an enrichment provider or projected publicly.",
                ["Remove phone, WhatsApp, CPF, email, ownership, or credential data from identity fields."]));
        }

        var existing = await FindRunByIdempotencyKeyAsync(
            gateConnection,
            gateTransaction,
            businessId,
            idempotencyKey,
            cancellationToken);
        if (existing is not null)
        {
            if (!string.Equals(existing.InputFingerprint, inputFingerprint, StringComparison.Ordinal))
            {
                return Results.Conflict(new ApiError(
                    "enrichment_idempotency_conflict",
                    "The idempotency key was already used with a different automatic enrichment request.",
                    ["IncludeGooglePlaces is part of the request identity; use the original value or a new key."]));
            }

            await gateTransaction.CommitAsync(cancellationToken);
            var existingRun = await EnrichmentRepository.GetByRunIdAsync(
                configuration,
                existing.RunId,
                cancellationToken);
            return existingRun is null
                ? Results.Problem("The existing enrichment run could not be loaded.")
                : await ComposeRunResultAsync(configuration, existingRun, cancellationToken);
        }

        var evidence = BuildStoredEvidence(source).ToList();
        var storedEvidenceErrors = evidence
            .SelectMany((item, index) => EnrichmentPolicy.ValidateEvidence(item)
                .Select(error => $"evidence[{index}]: {error}"))
            .ToArray();
        if (storedEvidenceErrors.Length > 0)
        {
            return Results.Conflict(new ApiError(
                "stored_enrichment_source_invalid",
                "Stored source data failed the trusted enrichment policy before any provider request.",
                storedEvidenceErrors));
        }

        var warnings = new List<string>();
        if (request.IncludeGooglePlaces && GooglePlacesPolicy.IsReady(configuration))
        {
            try
            {
                var lookup = await googlePlacesClient.MatchAsync(
                    new GooglePlacesMatchRequest(source.DisplayName, source.City, source.State),
                    cancellationToken);
                var candidate = lookup.Candidates.FirstOrDefault();
                if (candidate is not null)
                {
                    var observedAt = DateTime.UtcNow;
                    evidence.Add(CreateGoogleMatchEvidence(candidate, observedAt));
                }
                else
                {
                    warnings.Add("Google Places returned no identity candidate; no provider content was persisted.");
                }
            }
            catch (GooglePlacesException exception)
            {
                warnings.Add($"Google Places was unavailable ({exception.Code}); stored trusted sources were still processed.");
            }
            catch (Exception exception) when (IsTransientGoogleFailure(exception, cancellationToken))
            {
                warnings.Add($"Google Places was temporarily unavailable ({exception.GetType().Name}); stored trusted sources were still processed.");
            }
        }
        else if (request.IncludeGooglePlaces)
        {
            warnings.Add("Google Places is disabled or unconfigured; no provider request was made.");
        }

        if (evidence.Count == 0)
        {
            return Results.Conflict(new ApiError(
                "trusted_enrichment_sources_required",
                "No allowed, attributable source is available for automatic enrichment.",
                ["Import an official CNPJ record or an explicitly validated local fixture."]));
        }

        var result = await RunAndComposeAsync(
            configuration,
            new EnrichmentRunRequest(
                businessId,
                idempotencyKey,
                evidence,
                ResolveActor(httpContext, configuration),
                inputFingerprint),
            cancellationToken);
        await gateTransaction.CommitAsync(cancellationToken);
        return warnings.Count == 0
            ? result
            : new ResultWithHeaders(result, new Dictionary<string, string>
            {
                ["X-VitrineFlow-Enrichment-Warnings"] = string.Join(" | ", warnings)
            });
    }

    public static string ComputeAutomaticRequestFingerprint(
        Guid businessId,
        string idempotencyKey,
        bool includeGooglePlaces)
    {
        var canonical = string.Join(
            "\n",
            "trusted-enrichment-automatic/1",
            businessId.ToString("D"),
            $"idempotency_key={idempotencyKey.Trim()}",
            $"include_google_places={includeGooglePlaces.ToString().ToLowerInvariant()}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    public static string ResolveActor(HttpContext httpContext, IConfiguration configuration)
    {
        var authenticatedName = httpContext.User.Identity?.IsAuthenticated == true
            ? httpContext.User.Identity.Name?.Trim()
            : null;
        return string.IsNullOrWhiteSpace(authenticatedName)
            ? AdminCredentialPolicy.GetUsername(configuration)
            : authenticatedName;
    }

    public static string? ClassifyStoredIdentitySource(bool isFictitious, string? sourceType) =>
        sourceType == EnrichmentPolicy.CnpjOpenData
            ? EnrichmentPolicy.CnpjOpenData
            : isFictitious && sourceType == BusinessImportPolicy.ManualValidated
                ? EnrichmentPolicy.ValidatedFixture
                : null;

    public static string ClassifyVerifiedWebsiteSource() => EnrichmentPolicy.ObservedWebsite;

    public static EnrichmentFieldEvidence CreateGoogleMatchEvidence(
        GooglePlaceMatchCandidate candidate,
        DateTime observedAt) =>
        new(
            EnrichmentPolicy.GooglePlaceMatchField,
            JsonSerializer.SerializeToElement(new
            {
                placeId = candidate.PlaceId,
                identityConfidence = candidate.IdentityConfidence,
                nameSimilarity = candidate.NameSimilarity,
                observedAt
            }),
            EnrichmentPolicy.GooglePlaces,
            candidate.PlaceId,
            observedAt,
            "google-places-match/1.0",
            ParseConfidence(candidate.IdentityConfidence),
            Attribution: "Google Maps");

    public static async Task<IResult> GetLatestAsync(
        IConfiguration configuration,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        var run = await EnrichmentRepository.GetLatestCompleteDraftAsync(
            configuration,
            businessId,
            cancellationToken);
        return run is null
            ? Results.NotFound(new ApiError(
                "enrichment_not_found",
                "No completed enrichment exists for the provided business.",
                [$"Business id: {businessId}"]))
            : Results.Ok(run);
    }

    public static async Task<IResult> GetByRunIdAsync(
        IConfiguration configuration,
        Guid runId,
        CancellationToken cancellationToken)
    {
        var run = await EnrichmentRepository.GetByRunIdAsync(configuration, runId, cancellationToken);
        return run is null
            ? Results.NotFound(new ApiError(
                "enrichment_not_found",
                "No enrichment exists for the provided run id.",
                [$"Run id: {runId}"]))
            : Results.Ok(run);
    }

    public static async Task<IResult> ListLatestAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var businesses = new List<(Guid Id, string Name)>();
        await using (var command = new NpgsqlCommand(
            "SELECT id, display_name FROM businesses ORDER BY updated_at DESC, display_name;",
            connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                businesses.Add((reader.GetGuid(0), reader.GetString(1)));
            }
        }

        var results = new List<LatestBusinessEnrichmentResponse>(businesses.Count);
        foreach (var business in businesses)
        {
            results.Add(new LatestBusinessEnrichmentResponse(
                business.Id,
                business.Name,
                await EnrichmentRepository.GetLatestCompleteDraftAsync(
                    configuration,
                    business.Id,
                    cancellationToken)));
        }

        return Results.Ok(results);
    }

    private static async Task<IResult> RunAndComposeAsync(
        IConfiguration configuration,
        EnrichmentRunRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var run = await EnrichmentRepository.RunAsync(configuration, request, cancellationToken);
            return await ComposeRunResultAsync(configuration, run, cancellationToken);
        }
        catch (EnrichmentValidationException exception)
        {
            return Results.BadRequest(new ApiError(
                "trusted_enrichment_validation_failed",
                exception.Message,
                exception.Errors));
        }
        catch (EnrichmentIdempotencyConflictException exception)
        {
            return Results.Conflict(new ApiError(
                "enrichment_idempotency_conflict",
                exception.Message,
                ["Use the original evidence when retrying this idempotency key, or use a new key for a changed snapshot."]));
        }
        catch (KeyNotFoundException exception)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No business was found for the enrichment request.",
                [exception.Message]));
        }
        catch (InvalidOperationException exception)
        {
            return Results.Conflict(new ApiError(
                "enrichment_operation_blocked",
                "The enrichment or preview composition was blocked by an operational gate.",
                [exception.Message]));
        }
    }

    private static async Task<IResult> ComposeRunResultAsync(
        IConfiguration configuration,
        EnrichmentRunResult run,
        CancellationToken cancellationToken)
    {
        if (!run.Draft.CanComposeAutomatically)
        {
            return Results.Json(new
            {
                enrichment = run,
                previewComposition = "blocked_by_conflict_or_missing_trusted_identity",
                externallyPublished = false
            }, statusCode: StatusCodes.Status202Accepted);
        }

        return await PreviewRepository.CreateFromEnrichmentAsync(
            configuration,
            run.BusinessId,
            run,
            cancellationToken);
    }

    private static async Task AcquireAutomaticRunGateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtextextended(@scope, 0));",
            connection,
            transaction);
        command.Parameters.AddWithValue(
            "scope",
            $"trusted-enrichment:{businessId:D}:{idempotencyKey}");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static bool IsTransientGoogleFailure(
        Exception exception,
        CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || exception is JsonException
        || exception is InvalidDataException
        || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private static async Task<ExistingAutomaticRun?> FindRunByIdempotencyKeyAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, input_fingerprint
            FROM enrichment_runs
            WHERE business_id = @businessId
              AND idempotency_key = @idempotencyKey
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("idempotencyKey", idempotencyKey);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new ExistingAutomaticRun(reader.GetGuid(0), reader.GetString(1))
            : null;
    }

    private static async Task<BusinessEnrichmentSource> ReadSourceAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT
                business.display_name,
                business.legal_name,
                business.segment,
                business.city,
                business.state,
                business.is_fictitious,
                source.source_name,
                source.source_type,
                source.source_url,
                source.obtained_at,
                source.external_id,
                source.confidence,
                website.website_url,
                website.final_url,
                website.status,
                website.checked_at,
                website.source
            FROM businesses business
            LEFT JOIN LATERAL (
                SELECT source_name, source_type, source_url, obtained_at, external_id, confidence
                FROM data_sources
                WHERE business_id = business.id
                ORDER BY obtained_at DESC, created_at DESC, id DESC
                LIMIT 1
            ) source ON true
            LEFT JOIN LATERAL (
                SELECT website_url, final_url, status, checked_at, source
                FROM website_checks
                WHERE business_id = business.id
                ORDER BY checked_at DESC, id DESC
                LIMIT 1
            ) website ON true
            WHERE business.id = @businessId;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new KeyNotFoundException($"Business id: {businessId}");
        }

        return new BusinessEnrichmentSource(
            businessId,
            reader.GetString(0),
            reader.IsDBNull(1) ? null : reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetBoolean(5),
            reader.IsDBNull(6) ? null : reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetString(8),
            reader.IsDBNull(9) ? null : reader.GetDateTime(9),
            reader.IsDBNull(10) ? null : reader.GetString(10),
            reader.IsDBNull(11) ? null : reader.GetString(11),
            reader.IsDBNull(12) ? null : reader.GetString(12),
            reader.IsDBNull(13) ? null : reader.GetString(13),
            reader.IsDBNull(14) ? null : reader.GetString(14),
            reader.IsDBNull(15) ? null : reader.GetDateTime(15),
            reader.IsDBNull(16) ? null : reader.GetString(16));
    }

    private static IEnumerable<EnrichmentFieldEvidence> BuildStoredEvidence(BusinessEnrichmentSource source)
    {
        var identitySource = ClassifyStoredIdentitySource(source.IsFictitious, source.SourceType);
        if (identitySource == EnrichmentPolicy.CnpjOpenData
            && source.SourceUrl is not null
            && source.ObtainedAt is not null)
        {
            foreach (var item in BusinessIdentityEvidence(
                source,
                EnrichmentPolicy.CnpjOpenData,
                source.SourceUrl,
                source.ObtainedAt.Value,
                EnrichmentConfidence.High))
            {
                yield return item;
            }
        }
        else if (identitySource == EnrichmentPolicy.ValidatedFixture
            && source.ObtainedAt is not null)
        {
            foreach (var item in BusinessIdentityEvidence(
                source,
                EnrichmentPolicy.ValidatedFixture,
                $"validated-fixture:{source.BusinessId:D}",
                source.ObtainedAt.Value,
                EnrichmentConfidence.High))
            {
                yield return item;
            }
        }

        var website = source.FinalUrl ?? source.WebsiteUrl;
        if (source.WebsiteStatus == "verified"
            && source.WebsiteCheckedAt is not null
            && Uri.TryCreate(website, UriKind.Absolute, out var websiteUri)
            && websiteUri.Scheme is "http" or "https")
        {
            yield return new EnrichmentFieldEvidence(
                "website",
                JsonSerializer.SerializeToElement(website),
                ClassifyVerifiedWebsiteSource(),
                website!,
                source.WebsiteCheckedAt.Value,
                "website-presence/1.0",
                EnrichmentConfidence.Low);
        }
    }

    private static IEnumerable<EnrichmentFieldEvidence> BusinessIdentityEvidence(
        BusinessEnrichmentSource source,
        string sourceType,
        string sourceReference,
        DateTime observedAt,
        EnrichmentConfidence confidence,
        string? authorizationReference = null,
        DateTime? authorizedAt = null)
    {
        yield return Evidence("business_name", source.DisplayName);
        if (!string.IsNullOrWhiteSpace(source.LegalName))
        {
            yield return Evidence("legal_name", source.LegalName);
        }

        yield return Evidence("segment", source.Segment);
        yield return Evidence("city", source.City);
        yield return Evidence("state", source.State);
        yield return Evidence("location", $"{source.City}, {source.State}");

        EnrichmentFieldEvidence Evidence(string field, string value) => new(
            field,
            JsonSerializer.SerializeToElement(value),
            sourceType,
            sourceReference,
            observedAt,
            ExtractorVersion,
            confidence,
            AuthorizationReference: authorizationReference,
            AuthorizedAt: authorizedAt);
    }

    private static EnrichmentConfidence ParseConfidence(string confidence) => confidence switch
    {
        "high" => EnrichmentConfidence.High,
        "medium" => EnrichmentConfidence.Medium,
        _ => EnrichmentConfidence.Low
    };

    private sealed record ExistingAutomaticRun(Guid RunId, string InputFingerprint);

    private sealed record BusinessEnrichmentSource(
        Guid BusinessId,
        string DisplayName,
        string? LegalName,
        string Segment,
        string City,
        string State,
        bool IsFictitious,
        string? SourceName,
        string? SourceType,
        string? SourceUrl,
        DateTime? ObtainedAt,
        string? ExternalId,
        string? SourceConfidence,
        string? WebsiteUrl,
        string? FinalUrl,
        string? WebsiteStatus,
        DateTime? WebsiteCheckedAt,
        string? WebsiteSource);

    private sealed class ResultWithHeaders(
        IResult inner,
        IReadOnlyDictionary<string, string> headers) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            foreach (var header in headers)
            {
                httpContext.Response.Headers.Append(header.Key, header.Value);
            }

            await inner.ExecuteAsync(httpContext);
        }
    }
}
