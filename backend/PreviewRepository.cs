using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;

public sealed record PreviewContentResponse(
    Guid Id,
    string BusinessName,
    string Segment,
    string City,
    string State,
    string TemplateKey,
    string Notice,
    string HeroTitle,
    string HeroIntroduction,
    IReadOnlyList<string> PlaceholderServices,
    DateTime ExpiresAt);

public static class PreviewRepository
{
    private const string TemplateKey = "climatizacao-v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<IResult> CreateAsync(
        IConfiguration configuration,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        Guid scoreId;
        string displayName;
        string segment;
        string city;
        string state;
        string? reviewDecision;

        await using (var command = new NpgsqlCommand(
            """
            SELECT
                score.id,
                business.display_name,
                business.segment,
                business.city,
                business.state,
                review.decision
            FROM businesses business
            INNER JOIN LATERAL (
                SELECT id
                FROM lead_scores
                WHERE business_id = business.id
                  AND result IS NOT NULL
                ORDER BY scored_at DESC
                LIMIT 1
            ) score ON true
            LEFT JOIN LATERAL (
                SELECT decision
                FROM qualification_reviews
                WHERE lead_score_id = score.id
                ORDER BY reviewed_at DESC
                LIMIT 1
            ) review ON true
            WHERE business.id = @businessId;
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
            displayName = reader.GetString(1);
            segment = reader.GetString(2);
            city = reader.GetString(3);
            state = reader.GetString(4);
            reviewDecision = reader.IsDBNull(5) ? null : reader.GetString(5);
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
        if (existing is not null)
        {
            return Results.Ok(existing);
        }

        var previewId = Guid.NewGuid();
        var token = CreateToken();
        var createdAt = DateTime.UtcNow;
        var expirationDays = Math.Clamp(configuration.GetValue("Preview:ExpirationDays", 30), 1, 30);
        var expiresAt = createdAt.AddDays(expirationDays);
        var content = new PreviewContentResponse(
            previewId,
            displayName,
            segment,
            city,
            state,
            TemplateKey,
            "Demonstração conceitual não oficial. Conteúdo provisório sujeito à confirmação.",
            $"Uma presença digital mais clara para {displayName}",
            "Estrutura demonstrativa para organizar serviços, diferenciais e contato comercial sem publicar informações não confirmadas.",
            new[]
            {
                "Serviço principal — conteúdo a confirmar",
                "Atendimento técnico — conteúdo a confirmar",
                "Região de atendimento — conteúdo a confirmar"
            },
            expiresAt);

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO previews (
                id, business_id, lead_score_id, token, template_key, status, content, created_at, expires_at
            )
            VALUES (
                @id, @businessId, @scoreId, @token, @templateKey, 'active', @content::jsonb, @createdAt, @expiresAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", previewId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("token", token);
            command.Parameters.AddWithValue("templateKey", TemplateKey);
            command.Parameters.AddWithValue("content", JsonSerializer.Serialize(content, JsonOptions));
            command.Parameters.AddWithValue("createdAt", createdAt);
            command.Parameters.AddWithValue("expiresAt", expiresAt);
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
                'danilo',
                jsonb_build_object(
                    'business_id', @businessId,
                    'lead_score_id', @scoreId,
                    'template_key', @templateKey,
                    'expires_at', @expiresAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("previewId", previewId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("templateKey", TemplateKey);
            command.Parameters.AddWithValue("expiresAt", expiresAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/previews/{token}",
            BuildSummary(configuration, previewId, token, TemplateKey, "active", createdAt, expiresAt));
    }

    public static async Task<IResult> GetByTokenAsync(
        IConfiguration configuration,
        string token,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 24)
        {
            return Results.NotFound();
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT content::text, status, expires_at
            FROM previews
            WHERE token = @token;
            """,
            connection);
        command.Parameters.AddWithValue("token", token);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return Results.NotFound();
        }

        var status = reader.GetString(1);
        var expiresAt = reader.GetDateTime(2);
        if (status != "active" || expiresAt <= DateTime.UtcNow)
        {
            return Results.Problem(
                title: "Preview unavailable",
                detail: "This private preview has expired or was revoked.",
                statusCode: StatusCodes.Status410Gone);
        }

        var content = JsonSerializer.Deserialize<PreviewContentResponse>(reader.GetString(0), JsonOptions);
        return content is null ? Results.Problem("Stored preview content is invalid.") : Results.Ok(content);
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
        DateTime expiresAt) =>
        new(
            id,
            $"{GetPublicBaseUrl(configuration)}/preview/{token}",
            templateKey,
            expiresAt <= DateTime.UtcNow && status == "active" ? "expired" : status,
            createdAt,
            expiresAt);

    private static async Task<PreviewSummary?> FindActiveByBusinessAsync(
        IConfiguration configuration,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, token, template_key, status, created_at, expires_at
            FROM previews
            WHERE business_id = @businessId
              AND status = 'active'
              AND expires_at > now()
            ORDER BY created_at DESC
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

        return BuildSummary(
            configuration,
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetDateTime(4),
            reader.GetDateTime(5));
    }

    private static string CreateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
