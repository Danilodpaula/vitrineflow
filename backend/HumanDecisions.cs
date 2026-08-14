using Npgsql;

public sealed record RecordHumanDecisionRequest(string Decision, string Reason);

public sealed record HumanDecisionResponse(
    Guid Id,
    string ActionType,
    string Decision,
    string Reason,
    string Actor,
    DateTime DecidedAt);

public sealed record BusinessHumanDecisionsResponse(
    Guid BusinessId,
    string BusinessName,
    string Segment,
    string City,
    string State,
    bool IsBlocked,
    IReadOnlyList<HumanDecisionResponse> Decisions);

public sealed record HumanDecisionsResponse(
    IReadOnlyList<string> RequiredActions,
    IReadOnlyList<BusinessHumanDecisionsResponse> Businesses);

public sealed record HumanDecisionGateResponse(
    Guid BusinessId,
    string ActionType,
    bool Authorized,
    string Status,
    HumanDecisionResponse? LatestDecision);

public sealed record HumanDecisionSnapshot(
    Guid Id,
    string ActionType,
    string Decision,
    string Reason,
    string Actor,
    DateTime DecidedAt);

public static class HumanDecisionPolicy
{
    public static readonly string[] RequiredActions =
        ["contact", "proposal", "publication", "billing"];

    public static readonly string[] Decisions =
        ["approved", "rejected", "deferred"];

    public static IReadOnlyList<string> Validate(string? actionType, RecordHumanDecisionRequest request)
    {
        var errors = new List<string>();
        var normalizedAction = Normalize(actionType);
        var normalizedDecision = Normalize(request.Decision);
        var reason = request.Reason?.Trim() ?? string.Empty;

        if (!RequiredActions.Contains(normalizedAction, StringComparer.Ordinal))
        {
            errors.Add($"actionType must be one of: {string.Join(", ", RequiredActions)}.");
        }

        if (!Decisions.Contains(normalizedDecision, StringComparer.Ordinal))
        {
            errors.Add($"decision must be one of: {string.Join(", ", Decisions)}.");
        }

        if (reason.Length is < 5 or > 500)
        {
            errors.Add("reason must contain between 5 and 500 characters.");
        }

        return errors;
    }

    public static bool RequiresApprovalForContactType(string? contactType) =>
        Normalize(contactType) is "outreach" or "follow_up" or "meeting";

    public static bool IsAuthorized(HumanDecisionSnapshot? latestDecision, DateTime actionAt) =>
        latestDecision is not null
        && latestDecision.Decision == "approved"
        && latestDecision.DecidedAt <= actionAt;

    public static bool CanRecordOrAuthorizeForCommercialStatus(string? status) =>
        !CommercialPipelinePolicy.IsCommerciallyClosed(status);

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;
}

public static class HumanDecisionRepository
{
    public static async Task<IResult> ListAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var businesses = new List<BusinessDecisionBuilder>();

        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business.id,
                business.display_name,
                business.segment,
                business.city,
                business.state,
                business.status = 'blocked' OR EXISTS (
                    SELECT 1 FROM blocklist_entries block
                    WHERE block.business_id = business.id
                )
            FROM businesses business
            ORDER BY business.updated_at DESC, business.display_name;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                businesses.Add(new BusinessDecisionBuilder(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetBoolean(5)));
            }
        }

        var byBusinessId = businesses.ToDictionary(business => business.BusinessId);
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, business_id, action_type, decision, reason, actor, decided_at
            FROM (
                SELECT
                    human_decision.*,
                    row_number() OVER (
                        PARTITION BY human_decision.business_id, human_decision.action_type
                        ORDER BY human_decision.decided_at DESC, human_decision.id DESC
                    ) AS position
                FROM human_decisions human_decision
            ) ranked
            WHERE position <= 10
            ORDER BY decided_at DESC, id DESC;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!byBusinessId.TryGetValue(reader.GetGuid(1), out var business))
                {
                    continue;
                }

                business.Decisions.Add(new HumanDecisionResponse(
                    reader.GetGuid(0),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetDateTime(6)));
            }
        }

        return Results.Ok(new HumanDecisionsResponse(
            HumanDecisionPolicy.RequiredActions,
            businesses.Select(business => business.Build()).ToArray()));
    }

    public static async Task<IResult> RecordAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        string actionType,
        RecordHumanDecisionRequest request,
        CancellationToken cancellationToken)
    {
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = HumanDecisionPolicy.Validate(actionType, request);
        if (errors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The human decision is invalid.",
                errors));
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var exists = await BusinessExistsAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken);
        if (!exists)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        var currentCommercialStatus = await CommercialOperationsRepository.ReadCurrentPipelineStatusAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        if (!HumanDecisionPolicy.CanRecordOrAuthorizeForCommercialStatus(currentCommercialStatus))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        var normalizedAction = HumanDecisionPolicy.Normalize(actionType);
        var normalizedDecision = HumanDecisionPolicy.Normalize(request.Decision);
        var reason = request.Reason.Trim();
        var decidedAt = DateTime.UtcNow;
        var decisionId = Guid.NewGuid();

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO human_decisions (
                id, business_id, action_type, decision, reason, actor, decided_at
            )
            VALUES (
                @id, @businessId, @actionType, @decision, @reason, @actor, @decidedAt
            );

            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @auditId,
                'business',
                @businessId,
                'human_decision_recorded',
                @actor,
                jsonb_build_object(
                    'decision_id', @id,
                    'action_type', @actionType,
                    'decision', @decision,
                    'reason', @reason,
                    'decided_at', @decidedAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", decisionId);
            command.Parameters.AddWithValue("auditId", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("actionType", normalizedAction);
            command.Parameters.AddWithValue("decision", normalizedDecision);
            command.Parameters.AddWithValue("reason", reason);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("decidedAt", decidedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/businesses/{businessId}/human-decisions/{normalizedAction}/{decisionId}",
            new HumanDecisionResponse(
                decisionId,
                normalizedAction,
                normalizedDecision,
                reason,
                actor,
                decidedAt));
    }

    public static async Task<IResult> GetGateAsync(
        IConfiguration configuration,
        Guid businessId,
        string actionType,
        CancellationToken cancellationToken)
    {
        var normalizedAction = HumanDecisionPolicy.Normalize(actionType);
        if (!HumanDecisionPolicy.RequiredActions.Contains(normalizedAction, StringComparer.Ordinal))
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The requested action gate is invalid.",
                new[] { $"actionType must be one of: {string.Join(", ", HumanDecisionPolicy.RequiredActions)}." }));
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (!await BusinessExistsAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: false,
            cancellationToken))
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        var currentCommercialStatus = await CommercialOperationsRepository.ReadCurrentPipelineStatusAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        if (!HumanDecisionPolicy.CanRecordOrAuthorizeForCommercialStatus(currentCommercialStatus))
        {
            return CommercialOperationsRepository.CommerciallyClosedResult(businessId);
        }

        var latest = await ReadLatestAsync(
            connection,
            transaction,
            businessId,
            normalizedAction,
            cancellationToken);
        var authorized = HumanDecisionPolicy.IsAuthorized(latest, DateTime.UtcNow);
        return Results.Ok(new HumanDecisionGateResponse(
            businessId,
            normalizedAction,
            authorized,
            authorized ? "approved" : latest?.Decision ?? "pending",
            ToResponse(latest)));
    }

    public static async Task<HumanDecisionSnapshot?> ReadLatestAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string actionType,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, action_type, decision, reason, actor, decided_at
            FROM human_decisions
            WHERE business_id = @businessId
              AND action_type = @actionType
            ORDER BY decided_at DESC, id DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("actionType", HumanDecisionPolicy.Normalize(actionType));

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new HumanDecisionSnapshot(
                reader.GetGuid(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetDateTime(5))
            : null;
    }

    public static IResult ApprovalRequiredResult(
        Guid businessId,
        string actionType,
        HumanDecisionSnapshot? latestDecision = null) =>
        Results.Conflict(new ApiError(
            "human_decision_required",
            "A persisted human approval is required before this action.",
            new[]
            {
                $"Business id: {businessId}",
                $"Action type: {HumanDecisionPolicy.Normalize(actionType)}",
                $"Current decision: {latestDecision?.Decision ?? "pending"}"
            }));

    private static HumanDecisionResponse? ToResponse(HumanDecisionSnapshot? decision) =>
        decision is null
            ? null
            : new HumanDecisionResponse(
                decision.Id,
                decision.ActionType,
                decision.Decision,
                decision.Reason,
                decision.Actor,
                decision.DecidedAt);

    private static async Task<bool> BusinessExistsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        bool lockForUpdate,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            lockForUpdate
                ? "SELECT 1 FROM businesses WHERE id = @businessId FOR UPDATE;"
                : "SELECT 1 FROM businesses WHERE id = @businessId;",
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private sealed class BusinessDecisionBuilder
    {
        public BusinessDecisionBuilder(
            Guid businessId,
            string businessName,
            string segment,
            string city,
            string state,
            bool isBlocked)
        {
            BusinessId = businessId;
            BusinessName = businessName;
            Segment = segment;
            City = city;
            State = state;
            IsBlocked = isBlocked;
        }

        public Guid BusinessId { get; }
        public string BusinessName { get; }
        public string Segment { get; }
        public string City { get; }
        public string State { get; }
        public bool IsBlocked { get; }
        public List<HumanDecisionResponse> Decisions { get; } = new();

        public BusinessHumanDecisionsResponse Build() =>
            new(BusinessId, BusinessName, Segment, City, State, IsBlocked, Decisions);
    }
}
