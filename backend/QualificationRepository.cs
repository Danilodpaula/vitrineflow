using System.Text.Json;
using Npgsql;

public static class QualificationRepository
{
    private const string RuleVersion = "lead-qualification-v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public sealed record ReviewQualificationRequest(string Decision, string Reason);

    public static async Task<IResult> EvaluateAndStoreAsync(
        IConfiguration configuration,
        Guid businessId,
        LeadQualificationInput input,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var business = await FindBusinessAsync(connection, transaction, businessId, cancellationToken);
        if (business is null)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No fictitious business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        var canonicalInput = input with
        {
            LeadId = businessId.ToString(),
            BusinessName = business.Value.DisplayName,
            Segment = business.Value.Segment,
            HumanReviewedQualification = false,
            HumanConfirmedCommercialChannel = false
        };
        var result = LeadQualificationEngine.Evaluate(canonicalInput);

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO lead_scores (
                id,
                business_id,
                investment_capacity_score,
                digital_need_score,
                sales_ease_score,
                final_score,
                rule_version,
                justification,
                automatic_signals,
                manual_confirmations,
                result
            )
            VALUES (
                @id,
                @businessId,
                @investmentCapacityScore,
                @digitalNeedScore,
                @salesEaseScore,
                @finalScore,
                @ruleVersion,
                @justification::jsonb,
                @automaticSignals::jsonb,
                @manualConfirmations::jsonb,
                @result::jsonb
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("investmentCapacityScore", result.InvestmentCapacity.Score);
            command.Parameters.AddWithValue("digitalNeedScore", result.DigitalNeed.Score);
            command.Parameters.AddWithValue("salesEaseScore", result.SalesEase.Score);
            command.Parameters.AddWithValue("finalScore", result.FinalScore);
            command.Parameters.AddWithValue("ruleVersion", RuleVersion);
            command.Parameters.AddWithValue("justification", JsonSerializer.Serialize(result.Decision, JsonOptions));
            command.Parameters.AddWithValue("automaticSignals", JsonSerializer.Serialize(result.AutomaticSignals, JsonOptions));
            command.Parameters.AddWithValue("manualConfirmations", JsonSerializer.Serialize(result.ManualConfirmations, JsonOptions));
            command.Parameters.AddWithValue("result", JsonSerializer.Serialize(result, JsonOptions));
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'lead_qualification_evaluated',
                'local-api',
                jsonb_build_object(
                    'rule_version', @ruleVersion,
                    'final_score', @finalScore,
                    'decision', @decision
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("ruleVersion", RuleVersion);
            command.Parameters.AddWithValue("finalScore", result.FinalScore);
            command.Parameters.AddWithValue("decision", result.Decision.Action);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(result);
    }

    public static async Task<IResult> ListLatestAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var results = await ReadLatestAsync(configuration, cancellationToken);
        return Results.Ok(results);
    }

    public static async Task<IResult> ListPreviewQueueAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var results = await ReadLatestAsync(configuration, cancellationToken);
        return Results.Ok(results.Where(result => result.Decision.CanEnterPreviewQueue));
    }

    public static async Task<IResult> ReviewAsync(
        IConfiguration configuration,
        Guid businessId,
        ReviewQualificationRequest request,
        CancellationToken cancellationToken)
    {
        var decision = request.Decision?.Trim().ToLowerInvariant() ?? string.Empty;
        var reason = request.Reason?.Trim() ?? string.Empty;
        var errors = new List<string>();

        if (decision is not ("approved" or "rejected" or "deferred"))
        {
            errors.Add("decision must be approved, rejected or deferred.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            errors.Add("reason is required.");
        }
        else if (reason.Length > 500)
        {
            errors.Add("reason must contain at most 500 characters.");
        }

        if (errors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The qualification review is invalid.",
                errors));
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        Guid scoreId;
        LeadQualificationResult result;
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, result::text
            FROM lead_scores
            WHERE business_id = @businessId
              AND result IS NOT NULL
            ORDER BY scored_at DESC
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
            result = JsonSerializer.Deserialize<LeadQualificationResult>(reader.GetString(1), JsonOptions)
                ?? throw new InvalidOperationException("Stored qualification result is invalid.");
        }

        if (decision == "approved" && !CanBeApproved(result))
        {
            return Results.Conflict(new ApiError(
                "qualification_not_eligible",
                "This qualification does not meet the minimum thresholds for preview approval.",
                new[] { "Final score must be at least 75 and both capacity and digital need must be at least 22." }));
        }

        var review = new QualificationReview(decision, reason, "danilo", DateTime.UtcNow);
        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO qualification_reviews (
                id, lead_score_id, business_id, decision, reason, actor, reviewed_at
            )
            VALUES (
                @id, @scoreId, @businessId, @decision, @reason, @actor, @reviewedAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("decision", review.Decision);
            command.Parameters.AddWithValue("reason", review.Reason);
            command.Parameters.AddWithValue("actor", review.Actor);
            command.Parameters.AddWithValue("reviewedAt", review.ReviewedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        if (decision != "approved")
        {
            await using var command = new NpgsqlCommand(
                """
                UPDATE previews
                SET status = 'revoked'
                WHERE business_id = @businessId
                  AND status = 'active';
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("businessId", businessId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                @action,
                @actor,
                jsonb_build_object(
                    'lead_score_id', @scoreId,
                    'decision', @decision,
                    'reason', @reason
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("action", $"qualification_{decision}");
            command.Parameters.AddWithValue("actor", review.Actor);
            command.Parameters.AddWithValue("scoreId", scoreId);
            command.Parameters.AddWithValue("decision", review.Decision);
            command.Parameters.AddWithValue("reason", review.Reason);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(ApplyReview(result, review));
    }

    public static LeadQualificationResult ApplyReview(
        LeadQualificationResult result,
        QualificationReview? review)
    {
        if (review is null)
        {
            if (!result.Decision.CanEnterPreviewQueue)
            {
                return result with { Review = null };
            }

            return result with
            {
                Decision = new QualificationDecision(
                    "high",
                    "human_review_before_preview",
                    true,
                    false,
                    new[] { "A qualificação aguarda uma decisão humana persistida antes do preview." }),
                Review = null
            };
        }

        var reviewedDecision = review.Decision switch
        {
            "approved" when CanBeApproved(result) => new QualificationDecision(
                "high",
                "enter_preview_queue",
                false,
                true,
                new[] { $"Aprovado por {review.Actor}: {review.Reason}" }),
            "rejected" => new QualificationDecision(
                "archive",
                "archive",
                false,
                false,
                new[] { $"Recusado por {review.Actor}: {review.Reason}" }),
            "deferred" => new QualificationDecision(
                "manual_review",
                "manual_review_before_investment",
                true,
                false,
                new[] { $"Adiado por {review.Actor}: {review.Reason}" }),
            _ => result.Decision
        };

        var manualConfirmations = review.Decision == "approved" && CanBeApproved(result)
            ? new[]
            {
                new QualificationEvidence(
                    "Revisão humana da pontuação",
                    "manual_confirmation",
                    $"Pontuação confirmada por {review.Actor} em decisão persistida."),
                new QualificationEvidence(
                    "Canal comercial público",
                    "manual_confirmation",
                    $"Canal comercial confirmado por {review.Actor} antes da liberação do preview.")
            }
            : result.ManualConfirmations;

        return result with
        {
            Decision = reviewedDecision,
            ManualConfirmations = manualConfirmations,
            Review = review
        };
    }

    private static async Task<IReadOnlyList<LeadQualificationResult>> ReadLatestAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT
                latest.result::text,
                review.decision,
                review.reason,
                review.actor,
                review.reviewed_at,
                preview.id,
                preview.token,
                preview.template_key,
                preview.status,
                preview.created_at,
                preview.expires_at
            FROM (
                SELECT DISTINCT ON (business_id) id, business_id, scored_at, result
                FROM lead_scores
                WHERE result IS NOT NULL
                ORDER BY business_id, scored_at DESC
            ) latest
            LEFT JOIN LATERAL (
                SELECT decision, reason, actor, reviewed_at
                FROM qualification_reviews
                WHERE lead_score_id = latest.id
                ORDER BY reviewed_at DESC
                LIMIT 1
            ) review ON true
            LEFT JOIN LATERAL (
                SELECT id, token, template_key, status, created_at, expires_at
                FROM previews
                WHERE business_id = latest.business_id
                ORDER BY created_at DESC
                LIMIT 1
            ) preview ON true
            ORDER BY latest.scored_at DESC;
            """,
            connection);

        var results = new List<LeadQualificationResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var result = JsonSerializer.Deserialize<LeadQualificationResult>(reader.GetString(0), JsonOptions);
            if (result is not null)
            {
                QualificationReview? review = null;
                if (!reader.IsDBNull(1))
                {
                    review = new QualificationReview(
                        reader.GetString(1),
                        reader.GetString(2),
                        reader.GetString(3),
                        reader.GetDateTime(4));
                }

                PreviewSummary? preview = null;
                if (!reader.IsDBNull(5))
                {
                    preview = PreviewRepository.BuildSummary(
                        configuration,
                        reader.GetGuid(5),
                        reader.GetString(6),
                        reader.GetString(7),
                        reader.GetString(8),
                        reader.GetDateTime(9),
                        reader.GetDateTime(10));
                }

                results.Add(ApplyReview(result, review) with { Preview = preview });
            }
        }

        return results.OrderByDescending(result => result.FinalScore).ToArray();
    }

    private static bool CanBeApproved(LeadQualificationResult result) =>
        result.FinalScore >= 75
        && result.InvestmentCapacity.Score >= 22
        && result.DigitalNeed.Score >= 22;

    private static async Task<(string DisplayName, string Segment)?> FindBusinessAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT display_name, segment
            FROM businesses
            WHERE id = @businessId
              AND is_fictitious = true;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetString(1));
    }
}
