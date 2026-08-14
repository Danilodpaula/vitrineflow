using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

public sealed record PreviewContentResponse(
    string BusinessName,
    string Segment,
    string City,
    string State,
    string TemplateKey,
    string Notice,
    string HeroTitle,
    string HeroIntroduction,
    IReadOnlyList<string> PlaceholderServices,
    DateTime ExpiresAt,
    bool IsEnriched = false,
    IReadOnlyList<string>? OmittedSections = null);

public sealed record ReviewPreviewRequest(string Decision, string Reason);

public sealed record PreviewIdentityProjection(
    string BusinessName,
    string Segment,
    string City,
    string State);

public static partial class PreviewAccessPolicy
{
    private static readonly HashSet<string> AccessibleStatuses =
        new(StringComparer.Ordinal) { "ready", "approved" };
    private static readonly HashSet<string> ExpirableStatuses =
        new(StringComparer.Ordinal) { "draft", "ready", "approved" };
    private static readonly HashSet<string> SupersedableStatuses =
        new(StringComparer.Ordinal) { "draft", "ready", "approved" };

    public static bool IsAccessible(string status, DateTime expiresAt, DateTime evaluatedAt) =>
        AccessibleStatuses.Contains(status) && expiresAt > evaluatedAt;

    public static string GetDisplayStatus(string status, DateTime expiresAt, DateTime evaluatedAt) =>
        ExpirableStatuses.Contains(status) && expiresAt <= evaluatedAt ? "expired" : status;

    public static bool IsSupersedable(string status) => SupersedableStatuses.Contains(status);

    public static bool IsTokenFormatValid(string? token) =>
        token is not null && PreviewTokenPattern().IsMatch(token);

    public static IReadOnlyList<string> ValidateReview(ReviewPreviewRequest request)
    {
        var errors = new List<string>();
        var decision = request.Decision?.Trim().ToLowerInvariant();
        var reason = request.Reason?.Trim();

        if (decision is not ("approved" or "rejected"))
        {
            errors.Add("decision must be approved or rejected.");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Length < 3)
        {
            errors.Add("reason must contain at least 3 characters.");
        }
        else if (reason.Length > 500)
        {
            errors.Add("reason must contain at most 500 characters.");
        }

        return errors;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{32}$", RegexOptions.CultureInvariant)]
    private static partial Regex PreviewTokenPattern();
}

public static class PreviewPublicContentPolicy
{
    public const string UnconfirmedValue = "A confirmar";

    public static PreviewIdentityProjection ProjectIdentity(
        string storedBusinessName,
        string storedSegment,
        string storedCity,
        string storedState,
        EnrichedPreviewDraft? draft)
    {
        if (draft is null)
        {
            return new PreviewIdentityProjection(
                storedBusinessName,
                storedSegment,
                storedCity,
                storedState);
        }

        return new PreviewIdentityProjection(
            draft.BusinessName ?? UnconfirmedValue,
            draft.Segment ?? UnconfirmedValue,
            ReadAssertion(draft, "city") ?? UnconfirmedValue,
            ReadAssertion(draft, "state") ?? UnconfirmedValue);
    }

    public static IReadOnlyList<string> Validate(PreviewContentResponse content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var errors = new List<string>();
        Check("businessName", content.BusinessName);
        Check("segment", content.Segment);
        Check("city", content.City);
        Check("state", content.State);
        Check("templateKey", content.TemplateKey);
        Check("notice", content.Notice);
        Check("heroTitle", content.HeroTitle);
        Check("heroIntroduction", content.HeroIntroduction);
        foreach (var service in content.PlaceholderServices)
        {
            Check("placeholderServices", service);
        }

        foreach (var section in content.OmittedSections ?? Array.Empty<string>())
        {
            Check("omittedSections", section);
        }

        return errors;

        void Check(string field, string? value)
        {
            if (!EnrichmentPolicy.IsSafePublicText(value))
            {
                errors.Add($"{field} contains restricted personal or credential data.");
            }
        }
    }

    private static string? ReadAssertion(EnrichedPreviewDraft draft, string field) =>
        draft.Assertions.TryGetValue(field, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim()
            : null;
}

public static class PreviewRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private sealed record PreviewVersion(Guid Id, int Version, string Status);
    private sealed record ActivePreview(PreviewSummary Summary, Guid? EnrichmentRunId);

    public static async Task<IResult> CreateAsync(
        IConfiguration configuration,
        HttpContext httpContext,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        var actor = AuthenticatedActorPolicy.Resolve(httpContext, configuration);
        var latestEnrichment = await EnrichmentRepository.GetLatestCompleteDraftAsync(
            configuration,
            businessId,
            cancellationToken);
        if (latestEnrichment is not null && !latestEnrichment.Draft.CanComposeAutomatically)
        {
            return Results.Conflict(new ApiError(
                "preview_enrichment_blocked",
                "The latest enrichment cannot be projected into a public preview.",
                ["Resolve conflicting or missing trusted identity fields before generating the preview."]));
        }

        return await CreateCoreAsync(
            configuration,
            businessId,
            latestEnrichment,
            actor,
            cancellationToken);
    }

    public static Task<IResult> CreateFromEnrichmentAsync(
        IConfiguration configuration,
        Guid businessId,
        EnrichmentRunResult enrichment,
        CancellationToken cancellationToken)
    {
        if (enrichment.BusinessId != businessId)
        {
            throw new InvalidOperationException("The enrichment run belongs to another business.");
        }

        if (!enrichment.Draft.CanComposeAutomatically)
        {
            throw new InvalidOperationException("The enrichment run is not safe for automatic preview composition.");
        }

        return CreateCoreAsync(
            configuration,
            businessId,
            enrichment,
            enrichment.Actor,
            cancellationToken);
    }

    private static async Task<IResult> CreateCoreAsync(
        IConfiguration configuration,
        Guid businessId,
        EnrichmentRunResult? enrichment,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        string displayName;
        string segment;
        string city;
        string state;

        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business.display_name,
                business.segment,
                business.city,
                business.state
            FROM businesses business
            WHERE business.id = @businessId
            FOR UPDATE OF business;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return Results.NotFound(new ApiError(
                    "qualification_not_found",
                    "No persisted qualification was found for the provided business.",
                    new[] { $"Business id: {businessId}" }));
            }

            displayName = reader.GetString(0);
            segment = reader.GetString(1);
            city = reader.GetString(2);
            state = reader.GetString(3);
        }

        // Read suppression and qualification only after the lock statement has
        // completed. Under READ COMMITTED, this gives both reads a fresh snapshot
        // if acquiring the row lock had to wait for a concurrent transaction.
        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        Guid scoreId;
        string? reviewDecision;
        await using (var command = new NpgsqlCommand(
            """
            SELECT
                score.id,
                review.decision
            FROM lead_scores score
            LEFT JOIN LATERAL (
                SELECT decision
                FROM qualification_reviews
                WHERE lead_score_id = score.id
                ORDER BY reviewed_at DESC, id DESC
                LIMIT 1
            ) review ON true
            WHERE score.business_id = @businessId
              AND score.result IS NOT NULL
            ORDER BY score.scored_at DESC, score.id DESC
            LIMIT 1;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return Results.NotFound(new ApiError(
                    "qualification_not_found",
                    "No persisted qualification was found for the provided business.",
                    new[] { $"Business id: {businessId}" }));
            }

            scoreId = reader.GetGuid(0);
            reviewDecision = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        if (reviewDecision != "approved")
        {
            return Results.Conflict(new ApiError(
                "preview_requires_approval",
                "A persisted human approval is required before generating a preview.",
                new[] { "Approve the latest qualification before generating a private preview." }));
        }

        var existing = await FindActiveByBusinessAsync(
            configuration,
            connection,
            transaction,
            businessId,
            cancellationToken);
        if (existing is not null
            && existing.EnrichmentRunId == enrichment?.RunId)
        {
            return Results.Ok(existing.Summary);
        }

        var previousVersion = await FindLatestVersionAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        var version = (previousVersion?.Version ?? 0) + 1;

        var previewId = Guid.NewGuid();
        var token = CreateToken();
        var createdAt = DateTime.UtcNow;
        var expirationDays = Math.Clamp(configuration.GetValue("Preview:ExpirationDays", 30), 1, 30);
        var expiresAt = createdAt.AddDays(expirationDays);
        var identity = PreviewPublicContentPolicy.ProjectIdentity(
            displayName,
            segment,
            city,
            state,
            enrichment?.Draft);
        var effectiveDisplayName = identity.BusinessName;
        var effectiveSegment = identity.Segment;
        var effectiveCity = identity.City;
        var effectiveState = identity.State;
        var template = PreviewTemplateCatalog.Select(effectiveSegment);
        var services = enrichment?.Draft.Services.Count > 0
            ? enrichment.Draft.Services
            : template.PlaceholderServices;
        var content = new PreviewContentResponse(
            effectiveDisplayName,
            effectiveSegment,
            effectiveCity,
            effectiveState,
            template.Key,
            enrichment is null
                ? "Demonstração conceitual não oficial. Conteúdo provisório sujeito à confirmação."
                : "Demonstração conceitual não oficial. Afirmações possuem proveniência registrada; demais conteúdo continua provisório.",
            enrichment?.Draft.HeroTitle ?? $"Uma presença digital mais clara para {effectiveDisplayName}",
            enrichment?.Draft.HeroIntroduction ?? template.HeroIntroduction,
            services,
            expiresAt,
            IsEnriched: enrichment is not null,
            OmittedSections: enrichment?.Draft.OmittedSections);
        var contentErrors = PreviewPublicContentPolicy.Validate(content);
        if (contentErrors.Count > 0)
        {
            return Results.Conflict(new ApiError(
                "preview_public_content_blocked",
                "Preview content contains data that cannot be exposed publicly.",
                contentErrors));
        }

        if (previousVersion is not null && PreviewAccessPolicy.IsSupersedable(previousVersion.Status))
        {
            await using var command = new NpgsqlCommand(
                """
                UPDATE previews
                SET status = 'superseded', updated_at = @createdAt
                WHERE id = @previousPreviewId;
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("createdAt", createdAt);
            command.Parameters.AddWithValue("previousPreviewId", previousVersion.Id);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO previews (
                id, business_id, lead_score_id, token, template_key, status, content, enrichment_run_id,
                created_at, expires_at, version, supersedes_preview_id, updated_at
            )
            VALUES (
                @id, @businessId, @scoreId, @token, @templateKey, 'ready', @content::jsonb, @enrichmentRunId,
                @createdAt, @expiresAt, @version, @supersedesPreviewId, @createdAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", previewId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("token", token);
            command.Parameters.AddWithValue("templateKey", template.Key);
            command.Parameters.AddWithValue("content", JsonSerializer.Serialize(content, JsonOptions));
            command.Parameters.Add("enrichmentRunId", NpgsqlDbType.Uuid).Value =
                enrichment is null ? DBNull.Value : enrichment.RunId;
            command.Parameters.AddWithValue("createdAt", createdAt);
            command.Parameters.AddWithValue("expiresAt", expiresAt);
            command.Parameters.AddWithValue("version", version);
            command.Parameters.Add("supersedesPreviewId", NpgsqlDbType.Uuid).Value =
                previousVersion is null ? DBNull.Value : previousVersion.Id;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'preview',
                @previewId,
                'private_preview_created',
                @actor,
                jsonb_build_object(
                    'business_id', @businessId,
                    'lead_score_id', @scoreId,
                    'template_key', @templateKey,
                    'enrichment_run_id', @enrichmentRunId,
                    'enrichment_content_fingerprint', @enrichmentContentFingerprint,
                    'version', @version,
                    'supersedes_preview_id', @supersedesPreviewId,
                    'expires_at', @expiresAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("previewId", previewId);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("templateKey", template.Key);
            command.Parameters.Add("enrichmentRunId", NpgsqlDbType.Uuid).Value =
                enrichment is null ? DBNull.Value : enrichment.RunId;
            command.Parameters.Add("enrichmentContentFingerprint", NpgsqlDbType.Text).Value =
                enrichment is null ? DBNull.Value : enrichment.ContentFingerprint;
            command.Parameters.AddWithValue("version", version);
            command.Parameters.Add("supersedesPreviewId", NpgsqlDbType.Uuid).Value =
                previousVersion is null ? DBNull.Value : previousVersion.Id;
            command.Parameters.AddWithValue("expiresAt", expiresAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/previews/{token}",
            BuildSummary(
                configuration,
                previewId,
                token,
                template.Key,
                "ready",
                createdAt,
                expiresAt,
                enrichment?.RunId));
    }

    public static async Task<IResult> GetByTokenAsync(
        IConfiguration configuration,
        HttpResponse response,
        string token,
        CancellationToken cancellationToken)
    {
        response.Headers.Append("X-Robots-Tag", "noindex, nofollow, noarchive");
        response.Headers.CacheControl = "no-store";

        if (!PreviewAccessPolicy.IsTokenFormatValid(token))
        {
            return PreviewNotFound();
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT content::text, status, expires_at, business_id
            FROM previews
            WHERE token = @token;
            """,
            connection);
        command.Parameters.AddWithValue("token", token);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return PreviewNotFound();
        }

        var status = reader.GetString(1);
        var expiresAt = reader.GetDateTime(2);
        var businessId = reader.GetGuid(3);
        var serializedContent = reader.GetString(0);
        await reader.DisposeAsync();
        if (!PreviewAccessPolicy.IsAccessible(status, expiresAt, DateTime.UtcNow))
        {
            return Results.Json(
                new ApiError(
                    "preview_unavailable",
                    "Este preview privado expirou ou teve o acesso revogado.",
                    new[] { "Solicite um novo link ao responsável pelo preview." }),
                statusCode: StatusCodes.Status410Gone);
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            connection,
            transaction: null,
            businessId,
            cancellationToken))
        {
            return Results.Json(
                new ApiError(
                    "preview_unavailable",
                    "Este preview privado não está mais disponível.",
                    ["Solicite uma nova avaliação antes de gerar outro preview."]),
                statusCode: StatusCodes.Status410Gone);
        }

        var content = JsonSerializer.Deserialize<PreviewContentResponse>(serializedContent, JsonOptions);
        if (content is null)
        {
            return Results.Problem("Stored preview content is invalid.");
        }

        if (PreviewPublicContentPolicy.Validate(content).Count > 0)
        {
            return Results.Json(
                new ApiError(
                    "preview_unavailable",
                    "Este preview privado não pode ser exibido com segurança.",
                    ["Solicite uma nova versão revisada ao responsável pelo preview."]),
                statusCode: StatusCodes.Status410Gone);
        }

        return Results.Ok(content);
    }

    public static async Task<IResult> ReviewAsync(
        IConfiguration configuration,
        HttpContext httpContext,
        Guid previewId,
        ReviewPreviewRequest request,
        CancellationToken cancellationToken)
    {
        var errors = PreviewAccessPolicy.ValidateReview(request);
        if (errors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "invalid_preview_review",
                "A decisão sobre o preview é inválida.",
                errors));
        }

        var decision = request.Decision.Trim().ToLowerInvariant();
        var reason = request.Reason.Trim();
        var actor = AuthenticatedActorPolicy.Resolve(httpContext, configuration);
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid businessId;
        await using (var command = new NpgsqlCommand(
            "SELECT business_id FROM previews WHERE id = @previewId;",
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("previewId", previewId);
            if (await command.ExecuteScalarAsync(cancellationToken) is not Guid foundBusinessId)
            {
                return PreviewByIdNotFound(previewId);
            }

            businessId = foundBusinessId;
        }

        await using (var command = new NpgsqlCommand(
            "SELECT id FROM businesses WHERE id = @businessId FOR UPDATE;",
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            if (await command.ExecuteScalarAsync(cancellationToken) is null)
            {
                return PreviewByIdNotFound(previewId);
            }
        }

        if (await CommercialOperationsRepository.IsCommerciallyClosedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        Guid leadScoreId;
        string token;
        string templateKey;
        string currentStatus;
        DateTime createdAt;
        DateTime expiresAt;

        await using (var command = new NpgsqlCommand(
            """
            SELECT business_id, lead_score_id, token, template_key, status, created_at, expires_at
            FROM previews
            WHERE id = @previewId
            FOR UPDATE;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("previewId", previewId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return PreviewByIdNotFound(previewId);
            }

            if (reader.GetGuid(0) != businessId)
            {
                return PreviewByIdNotFound(previewId);
            }

            leadScoreId = reader.GetGuid(1);
            token = reader.GetString(2);
            templateKey = reader.GetString(3);
            currentStatus = reader.GetString(4);
            createdAt = reader.GetDateTime(5);
            expiresAt = reader.GetDateTime(6);
        }

        if (decision == "approved")
        {
            if (await ContactOperationsRepository.IsBlockedAsync(
                connection,
                transaction,
                businessId,
                cancellationToken))
            {
                return ContactOperationsRepository.BlockedResult(businessId);
            }

            Guid? latestScoreId = null;
            string? latestReviewDecision = null;
            await using var command = new NpgsqlCommand(
                """
                SELECT score.id, review.decision
                FROM lead_scores score
                LEFT JOIN LATERAL (
                    SELECT decision
                    FROM qualification_reviews
                    WHERE lead_score_id = score.id
                    ORDER BY reviewed_at DESC, id DESC
                    LIMIT 1
                ) review ON true
                WHERE score.business_id = @businessId
                  AND score.result IS NOT NULL
                ORDER BY score.scored_at DESC, score.id DESC
                LIMIT 1;
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("businessId", businessId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                latestScoreId = reader.GetGuid(0);
                latestReviewDecision = reader.IsDBNull(1) ? null : reader.GetString(1);
            }

            if (latestScoreId != leadScoreId || latestReviewDecision != "approved")
            {
                return Results.Conflict(new ApiError(
                    "preview_qualification_changed",
                    "A qualificação vinculada a este preview não é mais a aprovação vigente.",
                    new[] { "Gere uma nova versão a partir da qualificação mais recente." }));
            }
        }

        var reviewedAt = DateTime.UtcNow;
        var displayStatus = PreviewAccessPolicy.GetDisplayStatus(currentStatus, expiresAt, reviewedAt);
        if (displayStatus == "expired")
        {
            return Results.Conflict(new ApiError(
                "preview_expired",
                "Este preview já expirou e não pode receber uma nova decisão.",
                new[] { "Gere uma nova versão antes de continuar." }));
        }

        if (currentStatus == "rejected" || (currentStatus == "approved" && decision == "approved"))
        {
            return Results.Conflict(new ApiError(
                "preview_review_conflict",
                "O preview já está neste estado ou teve seu acesso encerrado.",
                new[] { $"Estado atual: {currentStatus}." }));
        }

        if (currentStatus is not ("ready" or "approved"))
        {
            return Results.Conflict(new ApiError(
                "preview_not_ready",
                "O preview ainda não está pronto para esta decisão.",
                new[] { $"Estado atual: {currentStatus}." }));
        }

        await using (var command = new NpgsqlCommand(
            """
            UPDATE previews
            SET status = @decision, updated_at = @reviewedAt
            WHERE id = @previewId;

            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @auditId,
                'preview',
                @previewId,
                @action,
                @actor,
                jsonb_build_object(
                    'business_id', @businessId,
                    'previous_status', @currentStatus,
                    'decision', @decision,
                    'reason', @reason,
                    'reviewed_at', @reviewedAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("decision", decision);
            command.Parameters.AddWithValue("previewId", previewId);
            command.Parameters.AddWithValue("auditId", Guid.NewGuid());
            command.Parameters.AddWithValue("action", $"private_preview_{decision}");
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("currentStatus", currentStatus);
            command.Parameters.AddWithValue("reason", reason);
            command.Parameters.AddWithValue("reviewedAt", reviewedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(BuildSummary(
            configuration,
            previewId,
            token,
            templateKey,
            decision,
            createdAt,
            expiresAt));
    }

    public static string GetPublicBaseUrl(IConfiguration configuration) =>
        (configuration["Preview:PublicBaseUrl"] ?? "http://localhost:4173").TrimEnd('/');

    public static PreviewSummary BuildSummary(
        IConfiguration configuration,
        Guid id,
        string token,
        string templateKey,
        string status,
        DateTime createdAt,
        DateTime expiresAt,
        Guid? enrichmentRunId = null) =>
        new(
            id,
            $"{GetPublicBaseUrl(configuration)}/preview/{token}",
            templateKey,
            PreviewAccessPolicy.GetDisplayStatus(status, expiresAt, DateTime.UtcNow),
            createdAt,
            expiresAt,
            enrichmentRunId);

    private static async Task<ActivePreview?> FindActiveByBusinessAsync(
        IConfiguration configuration,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, token, template_key, status, created_at, expires_at, enrichment_run_id
            FROM previews
            WHERE business_id = @businessId
              AND status IN ('ready', 'approved')
              AND expires_at > clock_timestamp()
            ORDER BY version DESC, created_at DESC, id DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new ActivePreview(
            BuildSummary(
                configuration,
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetDateTime(4),
                reader.GetDateTime(5),
                reader.IsDBNull(6) ? null : reader.GetGuid(6)),
            reader.IsDBNull(6) ? null : reader.GetGuid(6));
    }

    private static async Task<PreviewVersion?> FindLatestVersionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, version, status
            FROM previews
            WHERE business_id = @businessId
            ORDER BY version DESC, created_at DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new PreviewVersion(reader.GetGuid(0), reader.GetInt32(1), reader.GetString(2))
            : null;
    }

    private static string CreateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

    private static IResult PreviewNotFound() =>
        Results.NotFound(new ApiError(
            "preview_not_found",
            "Este link de preview é inválido ou não existe.",
            new[] { "Confira se o endereço foi copiado por completo." }));

    private static IResult PreviewByIdNotFound(Guid previewId) =>
        Results.NotFound(new ApiError(
            "preview_not_found",
            "Nenhum preview foi encontrado para o identificador informado.",
            new[] { $"Preview id: {previewId}" }));
}
