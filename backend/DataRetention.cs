using Npgsql;
using System.Security.Cryptography;
using System.Text;

public sealed record DataRetentionSettings(
    bool Enabled,
    TimeSpan ScanInterval,
    int BatchSize,
    int ImportedUnanalyzedDays,
    int QualifiedUncontactedDays,
    int ContactedNoResponseDays,
    int InterestedOpportunityDays,
    int RefusedDetailsDays,
    int BackupDeletionPropagationDays);

public sealed record DataRetentionCutoffs(
    DateTime EvaluatedAt,
    DateTime ImportedUnanalyzedBefore,
    DateTime QualifiedUncontactedBefore,
    DateTime ContactedNoResponseBefore,
    DateTime InterestedOpportunityBefore,
    DateTime RefusedDetailsBefore);

public sealed record DataRetentionResult(
    bool Executed,
    DateTime StartedAt,
    DateTime CompletedAt,
    int ExpiredPreviewsDeleted,
    int ImportedUnanalyzedDeleted,
    int QualifiedUncontactedDeleted,
    int ContactedNoResponseDeleted,
    int InterestedOpportunitiesDeleted,
    int RefusedDetailsDeleted)
{
    public int BusinessesDeleted =>
        ImportedUnanalyzedDeleted
        + QualifiedUncontactedDeleted
        + ContactedNoResponseDeleted
        + InterestedOpportunitiesDeleted
        + RefusedDetailsDeleted;
}

public static class DataRetentionPolicy
{
    public const string SuppressionHashConfigurationKey = "Suppression:HashKey";
    private const string SuppressionHashVersion = "hmac-sha256:v1";

    public static readonly string[] ContactedNoResponseStatuses =
        ["attempted", "sent", "delivered", "follow_up_sent", "no_response"];

    public static readonly string[] InterestedStatuses =
        ["interested", "opportunity", "opportunity_interested"];

    public static readonly string[] RefusalStatuses =
        ["refused", "opted_out", "do_not_contact"];

    public static readonly string[] CommercialClosureStatuses =
        ["refused", "removed"];

    public static bool IsCommercialClosureStatus(string? status) =>
        CommercialClosureStatuses.Contains(
            status?.Trim().ToLowerInvariant() ?? string.Empty,
            StringComparer.Ordinal);

    public static DataRetentionSettings FromConfiguration(IConfiguration configuration) =>
        new(
            configuration.GetValue("Retention:Enabled", true),
            TimeSpan.FromHours(Math.Clamp(configuration.GetValue("Retention:ScanIntervalHours", 24), 1, 168)),
            Math.Clamp(configuration.GetValue("Retention:BatchSize", 500), 1, 5_000),
            Math.Clamp(configuration.GetValue("Retention:ImportedUnanalyzedDays", 30), 1, 365),
            Math.Clamp(configuration.GetValue("Retention:QualifiedUncontactedDays", 90), 1, 730),
            Math.Clamp(configuration.GetValue("Retention:ContactedNoResponseDays", 90), 1, 730),
            Math.Clamp(configuration.GetValue("Retention:InterestedOpportunityDays", 180), 1, 1_095),
            Math.Clamp(configuration.GetValue("Retention:RefusedDetailsDays", 30), 1, 365),
            Math.Clamp(configuration.GetValue("Retention:BackupDeletionPropagationDays", 30), 1, 90));

    public static DataRetentionCutoffs CalculateCutoffs(DataRetentionSettings settings, DateTime evaluatedAt)
    {
        var utcEvaluatedAt = evaluatedAt.Kind == DateTimeKind.Utc
            ? evaluatedAt
            : evaluatedAt.ToUniversalTime();

        return new DataRetentionCutoffs(
            utcEvaluatedAt,
            utcEvaluatedAt.AddDays(-settings.ImportedUnanalyzedDays),
            utcEvaluatedAt.AddDays(-settings.QualifiedUncontactedDays),
            utcEvaluatedAt.AddDays(-settings.ContactedNoResponseDays),
            utcEvaluatedAt.AddDays(-settings.InterestedOpportunityDays),
            utcEvaluatedAt.AddDays(-settings.RefusedDetailsDays));
    }

    public static string CreateSuppressionHash(
        string hashKey,
        string sourceType,
        string? externalId,
        string normalizedName,
        string normalizedSegment,
        string normalizedCity,
        string normalizedState)
    {
        if (!HomologationPolicy.IsStrongSecret(hashKey))
        {
            throw new InvalidOperationException(
                $"{SuppressionHashConfigurationKey} must contain at least 32 non-placeholder characters.");
        }

        var normalizedSourceType = sourceType.Trim().ToLowerInvariant();
        var identity = string.IsNullOrWhiteSpace(externalId)
            ? string.Join(
                '|',
                "composite",
                normalizedName.Trim().ToLowerInvariant(),
                normalizedSegment.Trim().ToLowerInvariant(),
                normalizedCity.Trim().ToLowerInvariant(),
                normalizedState.Trim().ToLowerInvariant())
            : string.Join(
                '|',
                "external",
                normalizedSourceType,
                externalId.Trim().ToLowerInvariant());
        var digest = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(hashKey),
            Encoding.UTF8.GetBytes(identity));
        return $"{SuppressionHashVersion}:{Convert.ToHexString(digest).ToLowerInvariant()}";
    }

    public static string CreateLegacySuppressionHash(
        string normalizedName,
        string normalizedSegment,
        string normalizedCity,
        string normalizedState)
    {
        var identity = string.Join(
            '|',
            normalizedName.Trim().ToLowerInvariant(),
            normalizedSegment.Trim().ToLowerInvariant(),
            normalizedCity.Trim().ToLowerInvariant(),
            normalizedState.Trim().ToLowerInvariant());
        return $"sha256:{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity))).ToLowerInvariant()}";
    }

    public static string GetSuppressionHashKey(IConfiguration configuration) =>
        configuration[SuppressionHashConfigurationKey]
        ?? throw new InvalidOperationException(
            $"{SuppressionHashConfigurationKey} is required for suppression operations.");
}

public static class DataRetentionRepository
{
    private const long AdvisoryLockKey = 8_607_202_608_07;

    public static async Task<DataRetentionResult> RunAsync(
        IConfiguration configuration,
        DateTime evaluatedAt,
        string actor,
        CancellationToken cancellationToken)
    {
        var settings = DataRetentionPolicy.FromConfiguration(configuration);
        var suppressionHashKey = DataRetentionPolicy.GetSuppressionHashKey(configuration);
        var cutoffs = DataRetentionPolicy.CalculateCutoffs(settings, evaluatedAt);
        var startedAt = DateTime.UtcNow;

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        if (!await TryAcquireLockAsync(connection, transaction, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return new DataRetentionResult(false, startedAt, DateTime.UtcNow, 0, 0, 0, 0, 0, 0);
        }

        var expiredPreviews = await DeleteExpiredPreviewsAsync(
            connection,
            transaction,
            cutoffs.EvaluatedAt,
            settings.BatchSize,
            cancellationToken);

        var refusedDetails = await DeleteRefusedBusinessesInBatchesAsync(
            connection,
            transaction,
            cutoffs.RefusedDetailsBefore,
            settings.BatchSize,
            suppressionHashKey,
            cancellationToken);

        var interestedOpportunities = await DeleteBusinessesInBatchesAsync(
            connection,
            transaction,
            """
            EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
                  AND lower(trim(contact.status)) = ANY(@interestedStatuses)
            )
            AND (
                SELECT MAX(contact.occurred_at)
                FROM contact_history contact
                WHERE contact.business_id = business.id
            ) <= @cutoff
            """,
            cutoffs.InterestedOpportunityBefore,
            settings.BatchSize,
            cancellationToken);

        var contactedNoResponse = await DeleteBusinessesInBatchesAsync(
            connection,
            transaction,
            """
            EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
                  AND lower(trim(contact.status)) = ANY(@contactedNoResponseStatuses)
            )
            AND NOT EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
                  AND lower(trim(contact.status)) = ANY(@interestedStatuses)
            )
            AND NOT EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
                  AND lower(trim(contact.status)) = ANY(@refusalStatuses)
            )
            AND (
                SELECT MAX(contact.occurred_at)
                FROM contact_history contact
                WHERE contact.business_id = business.id
            ) <= @cutoff
            """,
            cutoffs.ContactedNoResponseBefore,
            settings.BatchSize,
            cancellationToken);

        var qualifiedUncontacted = await DeleteBusinessesInBatchesAsync(
            connection,
            transaction,
            """
            EXISTS (
                SELECT 1 FROM lead_scores score
                WHERE score.business_id = business.id
            )
            AND NOT EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
            )
            AND GREATEST(
                (
                    SELECT MAX(score.scored_at)
                    FROM lead_scores score
                    WHERE score.business_id = business.id
                ),
                COALESCE((
                    SELECT MAX(review.reviewed_at)
                    FROM qualification_reviews review
                    WHERE review.business_id = business.id
                ), '-infinity'::timestamptz)
            ) <= @cutoff
            """,
            cutoffs.QualifiedUncontactedBefore,
            settings.BatchSize,
            cancellationToken);

        var importedUnanalyzed = await DeleteBusinessesInBatchesAsync(
            connection,
            transaction,
            """
            NOT EXISTS (
                SELECT 1 FROM lead_scores score
                WHERE score.business_id = business.id
            )
            AND NOT EXISTS (
                SELECT 1 FROM contact_history contact
                WHERE contact.business_id = business.id
            )
            AND business.updated_at <= @cutoff
            """,
            cutoffs.ImportedUnanalyzedBefore,
            settings.BatchSize,
            cancellationToken);

        var completedAt = DateTime.UtcNow;
        var result = new DataRetentionResult(
            true,
            startedAt,
            completedAt,
            expiredPreviews,
            importedUnanalyzed,
            qualifiedUncontacted,
            contactedNoResponse,
            interestedOpportunities,
            refusedDetails);

        await RecordRunAsync(
            connection,
            transaction,
            actor,
            settings,
            result,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<bool> TryAcquireLockAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_try_advisory_xact_lock(@lockKey);",
            connection,
            transaction);
        command.Parameters.AddWithValue("lockKey", AdvisoryLockKey);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    private static async Task<int> DeleteExpiredPreviewsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateTime evaluatedAt,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var total = 0;
        int deleted;

        do
        {
            await using var command = new NpgsqlCommand(
                """
                WITH candidates AS MATERIALIZED (
                    SELECT id
                    FROM previews
                    WHERE expires_at <= @evaluatedAt
                    ORDER BY expires_at
                    LIMIT @batchSize
                    FOR UPDATE SKIP LOCKED
                ),
                deleted_audits AS (
                    DELETE FROM audit_logs audit
                    USING candidates candidate
                    WHERE audit.entity_id = candidate.id
                ),
                deleted AS (
                    DELETE FROM previews preview
                    USING candidates candidate
                    WHERE preview.id = candidate.id
                    RETURNING preview.id
                )
                SELECT count(*)::integer FROM deleted;
                """,
                connection,
                transaction);
            command.Parameters.AddWithValue("evaluatedAt", evaluatedAt);
            command.Parameters.AddWithValue("batchSize", batchSize);
            deleted = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            total += deleted;
        }
        while (deleted == batchSize);

        return total;
    }

    private static async Task<int> DeleteRefusedBusinessesInBatchesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        DateTime cutoff,
        int batchSize,
        string suppressionHashKey,
        CancellationToken cancellationToken)
    {
        var total = 0;

        while (true)
        {
            var candidates = new List<RefusedBusinessCandidate>();
            await using (var command = new NpgsqlCommand(
                """
                SELECT
                    business.id,
                    COALESCE(source.source_type, 'legacy_composite'),
                    source.external_id,
                    business.normalized_name,
                    business.normalized_segment,
                    business.normalized_city,
                    business.normalized_state,
                    GREATEST(
                        COALESCE((
                            SELECT MAX(blocked.blocked_at)
                            FROM blocklist_entries blocked
                            WHERE blocked.business_id = business.id
                        ), '-infinity'::timestamptz),
                        COALESCE((
                            SELECT MAX(contact.occurred_at)
                            FROM contact_history contact
                            WHERE contact.business_id = business.id
                              AND lower(trim(contact.status)) = ANY(@refusalStatuses)
                        ), '-infinity'::timestamptz),
                        COALESCE((
                            SELECT CASE
                                WHEN event.status = ANY(@commercialClosureStatuses)
                                    THEN event.occurred_at
                                ELSE '-infinity'::timestamptz
                            END
                            FROM commercial_pipeline_events event
                            WHERE event.business_id = business.id
                            ORDER BY event.occurred_at DESC, event.sequence_number DESC
                            LIMIT 1
                        ), '-infinity'::timestamptz)
                    ) AS refusal_at
                FROM businesses business
                LEFT JOIN LATERAL (
                    SELECT data_source.source_type, data_source.external_id
                    FROM data_sources data_source
                    WHERE data_source.business_id = business.id
                      AND data_source.external_id IS NOT NULL
                    ORDER BY data_source.obtained_at DESC, data_source.created_at DESC, data_source.id DESC
                    LIMIT 1
                ) source ON true
                WHERE GREATEST(
                    COALESCE((
                        SELECT MAX(blocked.blocked_at)
                        FROM blocklist_entries blocked
                        WHERE blocked.business_id = business.id
                    ), '-infinity'::timestamptz),
                    COALESCE((
                        SELECT MAX(contact.occurred_at)
                        FROM contact_history contact
                        WHERE contact.business_id = business.id
                          AND lower(trim(contact.status)) = ANY(@refusalStatuses)
                    ), '-infinity'::timestamptz),
                    COALESCE((
                        SELECT CASE
                            WHEN event.status = ANY(@commercialClosureStatuses)
                                THEN event.occurred_at
                            ELSE '-infinity'::timestamptz
                        END
                        FROM commercial_pipeline_events event
                        WHERE event.business_id = business.id
                        ORDER BY event.occurred_at DESC, event.sequence_number DESC
                        LIMIT 1
                    ), '-infinity'::timestamptz)
                ) <= @cutoff
                AND (
                    EXISTS (
                        SELECT 1 FROM blocklist_entries blocked
                        WHERE blocked.business_id = business.id
                    )
                    OR EXISTS (
                        SELECT 1 FROM contact_history contact
                        WHERE contact.business_id = business.id
                          AND lower(trim(contact.status)) = ANY(@refusalStatuses)
                    )
                    OR COALESCE((
                        SELECT event.status = ANY(@commercialClosureStatuses)
                        FROM commercial_pipeline_events event
                        WHERE event.business_id = business.id
                        ORDER BY event.occurred_at DESC, event.sequence_number DESC
                        LIMIT 1
                    ), false)
                )
                ORDER BY business.updated_at
                LIMIT @batchSize
                FOR UPDATE OF business SKIP LOCKED;
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("cutoff", cutoff);
                command.Parameters.AddWithValue("batchSize", batchSize);
                command.Parameters.AddWithValue("refusalStatuses", DataRetentionPolicy.RefusalStatuses);
                command.Parameters.AddWithValue(
                    "commercialClosureStatuses",
                    DataRetentionPolicy.CommercialClosureStatuses);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    candidates.Add(new RefusedBusinessCandidate(
                        reader.GetGuid(0),
                        DataRetentionPolicy.CreateSuppressionHash(
                            suppressionHashKey,
                            reader.GetString(1),
                            reader.IsDBNull(2) ? null : reader.GetString(2),
                            reader.GetString(3),
                            reader.GetString(4),
                            reader.GetString(5),
                            reader.GetString(6)),
                        reader.GetDateTime(7)));
                }
            }

            if (candidates.Count == 0)
            {
                return total;
            }

            var businessIds = candidates.Select(candidate => candidate.BusinessId).ToArray();
            await using (var command = new NpgsqlCommand(
                """
                DELETE FROM blocklist_entries
                WHERE business_id = ANY(@businessIds);

                INSERT INTO blocklist_entries (
                    id, business_id, business_identifier, reason, source, blocked_at
                )
                SELECT *
                FROM unnest(
                    @blockIds::uuid[],
                    @businessIds::uuid[],
                    @identifierHashes::text[],
                    @reasons::text[],
                    @sources::text[],
                    @blockedAts::timestamptz[]
                );
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("businessIds", businessIds);
                command.Parameters.AddWithValue("blockIds", candidates.Select(_ => Guid.NewGuid()).ToArray());
                command.Parameters.AddWithValue("identifierHashes", candidates.Select(candidate => candidate.IdentifierHash).ToArray());
                command.Parameters.AddWithValue("reasons", candidates.Select(_ => "do_not_contact").ToArray());
                command.Parameters.AddWithValue("sources", candidates.Select(_ => "retention_policy").ToArray());
                command.Parameters.AddWithValue("blockedAts", candidates.Select(candidate => candidate.RefusedAt).ToArray());
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var command = new NpgsqlCommand(
                """
                WITH candidate_previews AS (
                    SELECT preview.id
                    FROM previews preview
                    WHERE preview.business_id = ANY(@businessIds)
                ),
                deleted_audits AS (
                    DELETE FROM audit_logs audit
                    WHERE audit.entity_id = ANY(@businessIds)
                       OR audit.entity_id IN (SELECT id FROM candidate_previews)
                ),
                deleted AS (
                    DELETE FROM businesses business
                    WHERE business.id = ANY(@businessIds)
                    RETURNING business.id
                )
                SELECT count(*)::integer FROM deleted;
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("businessIds", businessIds);
                total += (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            }
        }
    }

    private static async Task<int> DeleteBusinessesInBatchesAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string predicate,
        DateTime cutoff,
        int batchSize,
        CancellationToken cancellationToken)
    {
        var total = 0;
        int deleted;

        do
        {
            var sql = $$"""
                WITH candidates AS MATERIALIZED (
                    SELECT business.id
                    FROM businesses business
                    WHERE NOT COALESCE((
                        SELECT event.status = ANY(@commercialClosureStatuses)
                        FROM commercial_pipeline_events event
                        WHERE event.business_id = business.id
                        ORDER BY event.occurred_at DESC, event.sequence_number DESC
                        LIMIT 1
                    ), false)
                      AND {{predicate}}
                    ORDER BY business.updated_at
                    LIMIT @batchSize
                    FOR UPDATE SKIP LOCKED
                ),
                candidate_previews AS (
                    SELECT preview.id
                    FROM previews preview
                    INNER JOIN candidates candidate ON candidate.id = preview.business_id
                ),
                deleted_audits AS (
                    DELETE FROM audit_logs audit
                    WHERE audit.entity_id IN (SELECT id FROM candidates)
                       OR audit.entity_id IN (SELECT id FROM candidate_previews)
                ),
                deleted AS (
                    DELETE FROM businesses business
                    USING candidates candidate
                    WHERE business.id = candidate.id
                    RETURNING business.id
                )
                SELECT count(*)::integer FROM deleted;
                """;

            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("cutoff", cutoff);
            command.Parameters.AddWithValue("batchSize", batchSize);
            command.Parameters.AddWithValue("contactedNoResponseStatuses", DataRetentionPolicy.ContactedNoResponseStatuses);
            command.Parameters.AddWithValue("interestedStatuses", DataRetentionPolicy.InterestedStatuses);
            command.Parameters.AddWithValue("refusalStatuses", DataRetentionPolicy.RefusalStatuses);
            command.Parameters.AddWithValue(
                "commercialClosureStatuses",
                DataRetentionPolicy.CommercialClosureStatuses);
            deleted = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            total += deleted;
        }
        while (deleted == batchSize);

        return total;
    }

    private static async Task RecordRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string actor,
        DataRetentionSettings settings,
        DataRetentionResult result,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, occurred_at, details)
            VALUES (
                @id,
                'system',
                NULL,
                'data_retention_completed',
                @actor,
                @completedAt,
                jsonb_build_object(
                    'expired_previews_deleted', @expiredPreviews,
                    'businesses_deleted', @businessesDeleted,
                    'imported_unanalyzed_deleted', @importedUnanalyzed,
                    'qualified_uncontacted_deleted', @qualifiedUncontacted,
                    'contacted_no_response_deleted', @contactedNoResponse,
                    'interested_opportunities_deleted', @interestedOpportunities,
                    'refused_details_deleted', @refusedDetails,
                    'backup_deletion_propagation_days', @backupDays
                )
            );
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("completedAt", result.CompletedAt);
        command.Parameters.AddWithValue("expiredPreviews", result.ExpiredPreviewsDeleted);
        command.Parameters.AddWithValue("businessesDeleted", result.BusinessesDeleted);
        command.Parameters.AddWithValue("importedUnanalyzed", result.ImportedUnanalyzedDeleted);
        command.Parameters.AddWithValue("qualifiedUncontacted", result.QualifiedUncontactedDeleted);
        command.Parameters.AddWithValue("contactedNoResponse", result.ContactedNoResponseDeleted);
        command.Parameters.AddWithValue("interestedOpportunities", result.InterestedOpportunitiesDeleted);
        command.Parameters.AddWithValue("refusedDetails", result.RefusedDetailsDeleted);
        command.Parameters.AddWithValue("backupDays", settings.BackupDeletionPropagationDays);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private sealed record RefusedBusinessCandidate(
        Guid BusinessId,
        string IdentifierHash,
        DateTime RefusedAt);
}

public sealed class DataRetentionWorker : BackgroundService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<DataRetentionWorker> _logger;

    public DataRetentionWorker(
        IConfiguration configuration,
        ILogger<DataRetentionWorker> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = DataRetentionPolicy.FromConfiguration(_configuration);
        if (!settings.Enabled)
        {
            _logger.LogInformation("Automatic data retention is disabled.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = await DataRetentionRepository.RunAsync(
                    _configuration,
                    DateTime.UtcNow,
                    "retention-worker",
                    stoppingToken);

                if (result.Executed)
                {
                    _logger.LogInformation(
                        "Data retention completed: {PreviewCount} previews and {BusinessCount} businesses deleted.",
                        result.ExpiredPreviewsDeleted,
                        result.BusinessesDeleted);
                }
                else
                {
                    _logger.LogInformation("Data retention skipped because another run holds the lock.");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Automatic data retention failed.");
            }

            try
            {
                await Task.Delay(settings.ScanInterval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
