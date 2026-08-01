using System.Text.Json;
using Npgsql;

public static class QualificationRepository
{
    private const string RuleVersion = "lead-qualification-v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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
            Segment = business.Value.Segment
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

    private static async Task<IReadOnlyList<LeadQualificationResult>> ReadLatestAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            SELECT DISTINCT ON (business_id) result::text
            FROM lead_scores
            WHERE result IS NOT NULL
            ORDER BY business_id, scored_at DESC;
            """,
            connection);

        var results = new List<LeadQualificationResult>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var result = JsonSerializer.Deserialize<LeadQualificationResult>(reader.GetString(0), JsonOptions);
            if (result is not null)
            {
                results.Add(result);
            }
        }

        return results.OrderByDescending(result => result.FinalScore).ToArray();
    }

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
