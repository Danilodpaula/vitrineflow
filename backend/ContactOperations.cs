using System.Text.Json;
using Npgsql;

public sealed record RecordContactRequest(
    string ContactType,
    string Channel,
    string Status,
    string Summary,
    bool WhatsAppOptIn = false,
    DateTime? OccurredAt = null);

public sealed record BlockBusinessRequest(string Reason);

public sealed record ContactEventResponse(
    Guid Id,
    string ContactType,
    string Channel,
    string Status,
    DateTime OccurredAt,
    string Summary,
    string Actor,
    bool WhatsAppOptIn);

public sealed record BusinessContactResponse(
    Guid BusinessId,
    string BusinessName,
    string Segment,
    string City,
    string State,
    string BusinessStatus,
    bool IsBlocked,
    DateTime? BlockedAt,
    string? BlockReason,
    IReadOnlyList<ContactEventResponse> Contacts);

public sealed record SuppressionEntryResponse(
    Guid Id,
    string Identifier,
    string Reason,
    string Source,
    DateTime BlockedAt,
    bool HasBusinessDetails);

public sealed record ContactOperationsResponse(
    IReadOnlyList<BusinessContactResponse> Businesses,
    IReadOnlyList<SuppressionEntryResponse> SuppressionList);

public sealed record BlockOperationResponse(
    Guid BusinessId,
    string Status,
    DateTime BlockedAt,
    string IdentifierHash,
    bool AlreadyBlocked);

public static class ContactOperationPolicy
{
    public static readonly string[] ContactTypes =
        ["outreach", "follow_up", "inbound", "meeting", "note"];

    public static readonly string[] Channels =
        ["email", "phone", "whatsapp", "in_person", "other"];

    public static readonly string[] RecordableStatuses =
        [
            "attempted",
            "sent",
            "delivered",
            "follow_up_sent",
            "no_response",
            "responded",
            "interested",
            "opportunity",
            "opportunity_interested",
            "scheduled",
            "note"
        ];

    public static IReadOnlyList<string> ValidateContact(RecordContactRequest request, DateTime now)
    {
        var errors = new List<string>();
        var contactType = Normalize(request.ContactType);
        var channel = Normalize(request.Channel);
        var status = Normalize(request.Status);
        var summary = request.Summary?.Trim() ?? string.Empty;

        if (!ContactTypes.Contains(contactType, StringComparer.Ordinal))
        {
            errors.Add($"contactType must be one of: {string.Join(", ", ContactTypes)}.");
        }

        if (!Channels.Contains(channel, StringComparer.Ordinal))
        {
            errors.Add($"channel must be one of: {string.Join(", ", Channels)}.");
        }

        if (!RecordableStatuses.Contains(status, StringComparer.Ordinal))
        {
            errors.Add($"status must be one of: {string.Join(", ", RecordableStatuses)}.");
        }

        if (summary.Length < 3 || summary.Length > 500)
        {
            errors.Add("summary must contain between 3 and 500 characters.");
        }

        if (request.OccurredAt is not null && request.OccurredAt.Value.ToUniversalTime() > now.AddMinutes(5))
        {
            errors.Add("occurredAt cannot be in the future.");
        }

        if (channel == "whatsapp" && contactType != "inbound" && !request.WhatsAppOptIn)
        {
            errors.Add("whatsAppOptIn is required for outbound WhatsApp records.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateBlock(BlockBusinessRequest request)
    {
        var reason = request.Reason?.Trim() ?? string.Empty;
        return reason.Length is < 5 or > 500
            ? new[] { "reason must contain between 5 and 500 characters." }
            : Array.Empty<string>();
    }

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;

    public static bool IsInterested(string status) =>
        DataRetentionPolicy.InterestedStatuses.Contains(Normalize(status), StringComparer.Ordinal);
}

public static class ContactOperationsRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<IResult> ListAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var businesses = new List<BusinessContactBuilder>();

        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business.id,
                business.display_name,
                business.segment,
                business.city,
                business.state,
                business.status,
                blocked.blocked_at,
                blocked.reason
            FROM businesses business
            LEFT JOIN LATERAL (
                SELECT blocked_at, reason
                FROM blocklist_entries block
                WHERE block.business_id = business.id
                ORDER BY blocked_at DESC, id DESC
                LIMIT 1
            ) blocked ON true
            WHERE business.is_fictitious = true
            ORDER BY business.updated_at DESC, business.display_name;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                businesses.Add(new BusinessContactBuilder(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    !reader.IsDBNull(6),
                    reader.IsDBNull(6) ? null : reader.GetDateTime(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }
        }

        var byBusinessId = businesses.ToDictionary(business => business.BusinessId);
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, business_id, contact_type, channel, status, occurred_at, summary, actor, metadata::text
            FROM (
                SELECT
                    contact.*,
                    row_number() OVER (
                        PARTITION BY contact.business_id
                        ORDER BY contact.occurred_at DESC, contact.id DESC
                    ) AS position
                FROM contact_history contact
            ) ranked
            WHERE position <= 20
            ORDER BY occurred_at DESC, id DESC;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var businessId = reader.GetGuid(1);
                if (!byBusinessId.TryGetValue(businessId, out var business))
                {
                    continue;
                }

                var metadata = JsonSerializer.Deserialize<ContactMetadata>(reader.GetString(8), JsonOptions);
                business.Contacts.Add(new ContactEventResponse(
                    reader.GetGuid(0),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetDateTime(5),
                    reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
                    reader.GetString(7),
                    metadata?.WhatsAppOptIn ?? false));
            }
        }

        var suppressionList = new List<SuppressionEntryResponse>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, business_identifier, reason, source, blocked_at, business_id IS NOT NULL
            FROM blocklist_entries
            ORDER BY blocked_at DESC, id DESC
            LIMIT 100;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                suppressionList.Add(new SuppressionEntryResponse(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetDateTime(4),
                    reader.GetBoolean(5)));
            }
        }

        return Results.Ok(new ContactOperationsResponse(
            businesses.Select(business => business.Build()).ToArray(),
            suppressionList));
    }

    public static async Task<IResult> RecordAsync(
        IConfiguration configuration,
        Guid businessId,
        RecordContactRequest request,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var errors = ContactOperationPolicy.ValidateContact(request, now);
        if (errors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The contact history entry is invalid.",
                errors));
        }

        var contactType = ContactOperationPolicy.Normalize(request.ContactType);
        var channel = ContactOperationPolicy.Normalize(request.Channel);
        var status = ContactOperationPolicy.Normalize(request.Status);
        var occurredAt = request.OccurredAt?.ToUniversalTime() ?? now;
        var summary = request.Summary.Trim();

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var businessState = await FindBusinessStateAsync(connection, transaction, businessId, cancellationToken);
        if (businessState is null)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No fictitious business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        if (businessState.Value.IsBlocked)
        {
            return BlockedResult(businessId);
        }

        if (HumanDecisionPolicy.RequiresApprovalForContactType(contactType))
        {
            var latestDecision = await HumanDecisionRepository.ReadLatestAsync(
                connection,
                transaction,
                businessId,
                "contact",
                cancellationToken);
            if (!HumanDecisionPolicy.IsAuthorized(latestDecision, occurredAt))
            {
                return HumanDecisionRepository.ApprovalRequiredResult(
                    businessId,
                    "contact",
                    latestDecision);
            }
        }

        var contactId = Guid.NewGuid();
        const string actor = "danilo";

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO contact_history (
                id, business_id, contact_type, channel, status, occurred_at, summary, actor, metadata
            )
            VALUES (
                @id, @businessId, @contactType, @channel, @status, @occurredAt, @summary, @actor,
                jsonb_build_object('whatsAppOptIn', @whatsAppOptIn)
            );

            UPDATE businesses
            SET
                status = @businessStatus,
                updated_at = GREATEST(updated_at, @occurredAt)
            WHERE id = @businessId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", contactId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("contactType", contactType);
            command.Parameters.AddWithValue("channel", channel);
            command.Parameters.AddWithValue("status", status);
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            command.Parameters.AddWithValue("summary", summary);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("whatsAppOptIn", request.WhatsAppOptIn);
            command.Parameters.AddWithValue(
                "businessStatus",
                ContactOperationPolicy.IsInterested(status) ? "opportunity_interested" : "contacted");
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'contact_history_recorded',
                @actor,
                jsonb_build_object(
                    'contact_id', @contactId,
                    'contact_type', @contactType,
                    'channel', @channel,
                    'status', @status,
                    'occurred_at', @occurredAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("contactId", contactId);
            command.Parameters.AddWithValue("contactType", contactType);
            command.Parameters.AddWithValue("channel", channel);
            command.Parameters.AddWithValue("status", status);
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/businesses/{businessId}/contacts/{contactId}",
            new ContactEventResponse(
                contactId,
                contactType,
                channel,
                status,
                occurredAt,
                summary,
                actor,
                request.WhatsAppOptIn));
    }

    public static async Task<IResult> BlockAsync(
        IConfiguration configuration,
        Guid businessId,
        BlockBusinessRequest request,
        CancellationToken cancellationToken)
    {
        var errors = ContactOperationPolicy.ValidateBlock(request);
        if (errors.Count > 0)
        {
            return Results.BadRequest(new ApiError(
                "validation_failed",
                "The operational block is invalid.",
                errors));
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var business = await FindBusinessIdentityAsync(connection, transaction, businessId, cancellationToken);
        if (business is null)
        {
            return Results.NotFound(new ApiError(
                "business_not_found",
                "No fictitious business was found for the provided id.",
                new[] { $"Business id: {businessId}" }));
        }

        var identifierHash = DataRetentionPolicy.CreateSuppressionHash(
            business.Value.NormalizedName,
            business.Value.NormalizedSegment,
            business.Value.NormalizedCity,
            business.Value.NormalizedState);
        var blockedAt = DateTime.UtcNow;

        if (business.Value.BlockedAt is not null)
        {
            await using (var command = new NpgsqlCommand(
                """
                UPDATE businesses
                SET status = 'blocked', updated_at = GREATEST(updated_at, @blockedAt)
                WHERE id = @businessId;

                UPDATE previews
                SET status = 'rejected', updated_at = @blockedAt
                WHERE business_id = @businessId
                  AND status IN ('ready', 'approved');
                """,
                connection,
                transaction))
            {
                command.Parameters.AddWithValue("businessId", businessId);
                command.Parameters.AddWithValue("blockedAt", business.Value.BlockedAt.Value);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return Results.Ok(new BlockOperationResponse(
                businessId,
                "blocked",
                business.Value.BlockedAt.Value,
                identifierHash,
                true));
        }

        var reason = request.Reason.Trim();
        const string actor = "danilo";
        await using (var command = new NpgsqlCommand(
            """
            UPDATE businesses
            SET status = 'blocked', updated_at = @blockedAt
            WHERE id = @businessId;

            UPDATE previews
            SET status = 'rejected', updated_at = @blockedAt
            WHERE business_id = @businessId
              AND status IN ('ready', 'approved');

            DELETE FROM blocklist_entries
            WHERE business_id = @businessId;

            INSERT INTO blocklist_entries (
                id, business_id, business_identifier, reason, source, blocked_at
            )
            VALUES (
                @blockId, @businessId, @identifierHash, @reason, 'manual_admin', @blockedAt
            );

            INSERT INTO contact_history (
                id, business_id, contact_type, channel, status, occurred_at, summary, actor, metadata
            )
            VALUES (
                @contactId, @businessId, 'note', 'other', 'do_not_contact', @blockedAt, @reason, @actor,
                '{"operationalBlock":true}'::jsonb
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("blockedAt", blockedAt);
            command.Parameters.AddWithValue("blockId", Guid.NewGuid());
            command.Parameters.AddWithValue("contactId", Guid.NewGuid());
            command.Parameters.AddWithValue("identifierHash", identifierHash);
            command.Parameters.AddWithValue("reason", reason);
            command.Parameters.AddWithValue("actor", actor);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                'business_contact_blocked',
                @actor,
                jsonb_build_object(
                    'reason', @reason,
                    'identifier_hash', @identifierHash,
                    'blocked_at', @blockedAt
                )
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", Guid.NewGuid());
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("reason", reason);
            command.Parameters.AddWithValue("identifierHash", identifierHash);
            command.Parameters.AddWithValue("blockedAt", blockedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return Results.Ok(new BlockOperationResponse(
            businessId,
            "blocked",
            blockedAt,
            identifierHash,
            false));
    }

    public static async Task<bool> IsBlockedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT EXISTS (
                SELECT 1
                FROM businesses business
                WHERE business.id = @businessId
                  AND (
                    business.status = 'blocked'
                    OR EXISTS (
                        SELECT 1 FROM blocklist_entries block
                        WHERE block.business_id = business.id
                    )
                  )
            );
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public static async Task<bool> IsSuppressedIdentityAsync(
        IConfiguration configuration,
        NormalizedBusinessImport business,
        CancellationToken cancellationToken)
    {
        var identifierHash = DataRetentionPolicy.CreateSuppressionHash(
            business.NormalizedName,
            business.NormalizedSegment,
            business.NormalizedCity,
            business.NormalizedState);
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT EXISTS (SELECT 1 FROM blocklist_entries WHERE business_identifier = @identifierHash);",
            connection);
        command.Parameters.AddWithValue("identifierHash", identifierHash);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken) ?? false);
    }

    public static IResult BlockedResult(Guid businessId) =>
        Results.Conflict(new ApiError(
            "business_blocked",
            "The business is operationally blocked and cannot receive new actions.",
            new[] { $"Business id: {businessId}" }));

    private static async Task<(bool IsBlocked, DateTime? BlockedAt)?> FindBusinessStateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT
                business.status = 'blocked' OR blocked.blocked_at IS NOT NULL,
                blocked.blocked_at
            FROM businesses business
            LEFT JOIN LATERAL (
                SELECT blocked_at
                FROM blocklist_entries block
                WHERE block.business_id = business.id
                ORDER BY blocked_at DESC, id DESC
                LIMIT 1
            ) blocked ON true
            WHERE business.id = @businessId
              AND business.is_fictitious = true
            FOR UPDATE OF business;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? (reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetDateTime(1))
            : null;
    }

    private static async Task<(
        string NormalizedName,
        string NormalizedSegment,
        string NormalizedCity,
        string NormalizedState,
        bool IsBlocked,
        DateTime? BlockedAt)?> FindBusinessIdentityAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT
                business.normalized_name,
                business.normalized_segment,
                business.normalized_city,
                business.normalized_state,
                business.status = 'blocked' OR blocked.blocked_at IS NOT NULL,
                blocked.blocked_at
            FROM businesses business
            LEFT JOIN LATERAL (
                SELECT blocked_at
                FROM blocklist_entries block
                WHERE block.business_id = business.id
                ORDER BY blocked_at DESC, id DESC
                LIMIT 1
            ) blocked ON true
            WHERE business.id = @businessId
              AND business.is_fictitious = true
            FOR UPDATE OF business;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return (
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetBoolean(4),
            reader.IsDBNull(5) ? null : reader.GetDateTime(5));
    }

    private sealed record ContactMetadata(bool WhatsAppOptIn = false);

    private sealed class BusinessContactBuilder
    {
        public BusinessContactBuilder(
            Guid businessId,
            string businessName,
            string segment,
            string city,
            string state,
            string businessStatus,
            bool isBlocked,
            DateTime? blockedAt,
            string? blockReason)
        {
            BusinessId = businessId;
            BusinessName = businessName;
            Segment = segment;
            City = city;
            State = state;
            BusinessStatus = businessStatus;
            IsBlocked = isBlocked || businessStatus == "blocked";
            BlockedAt = blockedAt;
            BlockReason = blockReason;
        }

        public Guid BusinessId { get; }
        public string BusinessName { get; }
        public string Segment { get; }
        public string City { get; }
        public string State { get; }
        public string BusinessStatus { get; }
        public bool IsBlocked { get; }
        public DateTime? BlockedAt { get; }
        public string? BlockReason { get; }
        public List<ContactEventResponse> Contacts { get; } = new();

        public BusinessContactResponse Build() =>
            new(
                BusinessId,
                BusinessName,
                Segment,
                City,
                State,
                BusinessStatus,
                IsBlocked,
                BlockedAt,
                BlockReason,
                Contacts);
    }
}
