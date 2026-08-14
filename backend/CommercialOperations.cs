using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;
using NpgsqlTypes;

public sealed record RecordCommercialPipelineEventRequest(
    string Status,
    string Reason,
    DateTime? OccurredAt = null);

public sealed record CommercialPipelineEventResponse(
    Guid Id,
    string Status,
    string Reason,
    string Source,
    string Actor,
    Guid? HumanDecisionId,
    DateTime OccurredAt,
    long SequenceNumber);

public sealed record CommercialPipelineBusinessResponse(
    Guid BusinessId,
    string BusinessName,
    string Segment,
    string City,
    string State,
    string CurrentStatus,
    bool IsBlocked,
    IReadOnlyList<CommercialPipelineEventResponse> History);

public sealed record CommercialPipelineResponse(
    IReadOnlyList<string> Statuses,
    IReadOnlyList<CommercialPipelineBusinessResponse> Businesses);

public sealed record GrantCommunicationConsentRequest(
    string Channel,
    string Origin,
    IReadOnlyList<string> Categories,
    string? Evidence = null,
    DateTime? ConsentedAt = null,
    DateTime? ExpiresAt = null);

public sealed record RevokeCommunicationConsentRequest(
    string Reason,
    IReadOnlyList<string>? Categories = null,
    DateTime? RevokedAt = null);

public sealed record CommunicationConsentEventResponse(
    Guid Id,
    string Channel,
    string EventType,
    string Origin,
    IReadOnlyList<string> Categories,
    string? Evidence,
    string Actor,
    DateTime OccurredAt,
    DateTime? ExpiresAt,
    long SequenceNumber);

public sealed record ActiveCommunicationConsentResponse(
    string Channel,
    string Category,
    string Origin,
    DateTime ConsentedAt,
    DateTime? ExpiresAt);

public sealed record CommunicationConsentListResponse(
    Guid BusinessId,
    IReadOnlyList<ActiveCommunicationConsentResponse> Active,
    IReadOnlyList<CommunicationConsentEventResponse> History);

public sealed record CommunicationConsentOperationsResponse(
    IReadOnlyList<CommunicationConsentListResponse> Businesses);

public sealed record CommunicationConsentSnapshot(
    string EventType,
    IReadOnlyList<string> Categories,
    DateTime OccurredAt,
    DateTime? ExpiresAt = null);

public sealed record RecordCommercialResponseRequest(
    string ResponseType,
    string Channel,
    string Summary,
    DateTime? OccurredAt = null);

public sealed record CommercialResponseRecord(
    Guid Id,
    Guid BusinessId,
    string ResponseType,
    string Channel,
    string Summary,
    string Actor,
    DateTime OccurredAt,
    string? PipelineStatus,
    bool GlobalBlockApplied,
    bool ExternallySent = false);

public sealed record BusinessCommercialResponsesResponse(
    Guid BusinessId,
    IReadOnlyList<CommercialResponseRecord> Responses);

public sealed record CommercialResponsesResponse(
    IReadOnlyList<BusinessCommercialResponsesResponse> Businesses);

public sealed record CreateCommercialTemplateRequest(
    string TemplateType,
    string SubjectTemplate,
    string BodyTemplate);

public sealed record ReviewCommercialTemplateRequest(string Decision, string Reason);

public sealed record RenderCommercialTemplateRequest(
    string SenderName,
    string SenderCompany,
    string ContactReason,
    string OptOutInstructions,
    string? ProposalSummary = null,
    string? WhatsAppInvitation = null,
    IReadOnlyDictionary<string, string>? Variables = null);

public sealed record CommercialTemplateReviewResponse(
    Guid Id,
    string Decision,
    string Reason,
    string Actor,
    DateTime ReviewedAt);

public sealed record CommercialTemplateResponse(
    Guid Id,
    string TemplateType,
    int Version,
    string SubjectTemplate,
    string BodyTemplate,
    string Actor,
    DateTime CreatedAt,
    CommercialTemplateReviewResponse? LatestReview);

public sealed record RenderedCommercialTemplateResponse(
    Guid TemplateId,
    Guid BusinessId,
    string TemplateType,
    int Version,
    string Subject,
    string Body,
    bool PreviewOnly,
    bool ExternallySent);

public static class CommercialPipelinePolicy
{
    public static readonly string[] Statuses =
        ["approved", "contacted", "interested", "refused", "no_response", "removed", "converted"];

    private static readonly IReadOnlyDictionary<string, string[]> AllowedTransitions =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["approved"] = ["contacted", "removed"],
            ["contacted"] = ["interested", "refused", "no_response", "removed"],
            ["interested"] = ["contacted", "refused", "no_response", "removed", "converted"],
            ["refused"] = ["removed"],
            ["no_response"] = ["contacted", "interested", "refused", "removed"],
            ["removed"] = [],
            ["converted"] = ["removed"]
        };

    public static IReadOnlyList<string> ValidateTransition(
        string? currentStatus,
        RecordCommercialPipelineEventRequest request,
        DateTime now,
        DateTime? latestOccurredAt = null)
    {
        var errors = new List<string>();
        var current = Normalize(currentStatus);
        var requested = Normalize(request.Status);
        var reason = request.Reason?.Trim() ?? string.Empty;
        var occurredAt = request.OccurredAt?.ToUniversalTime() ?? now;

        if (!Statuses.Contains(requested, StringComparer.Ordinal))
        {
            errors.Add($"status must be one of: {string.Join(", ", Statuses)}.");
        }

        if (reason.Length is < 3 or > 500)
        {
            errors.Add("reason must contain between 3 and 500 characters.");
        }

        if (occurredAt > now.AddMinutes(5))
        {
            errors.Add("occurredAt cannot be in the future.");
        }

        if (latestOccurredAt is not null && occurredAt < latestOccurredAt.Value)
        {
            errors.Add("occurredAt cannot precede the latest pipeline event.");
        }

        if (Statuses.Contains(requested, StringComparer.Ordinal))
        {
            if (string.IsNullOrEmpty(current) && requested != "approved")
            {
                errors.Add("the first pipeline status must be approved.");
            }
            else if (!string.IsNullOrEmpty(current) && !CanTransition(current, requested))
            {
                errors.Add($"pipeline transition from {current} to {requested} is not allowed.");
            }
        }

        return errors;
    }

    public static bool CanTransition(string? currentStatus, string? requestedStatus)
    {
        var current = Normalize(currentStatus);
        var requested = Normalize(requestedStatus);
        return AllowedTransitions.TryGetValue(current, out var allowed)
            && allowed.Contains(requested, StringComparer.Ordinal);
    }

    public static bool IsCommerciallyClosed(string? status) =>
        Normalize(status) is "refused" or "removed";

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;
}

public static class CommercialConsentPolicy
{
    public static readonly string[] Channels = ["email", "phone", "whatsapp", "in_person", "other"];

    private static readonly Regex CategoryPattern = new(
        "^[a-z0-9][a-z0-9_]{1,49}$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<string> ValidateGrant(
        GrantCommunicationConsentRequest request,
        DateTime now)
    {
        var errors = new List<string>();
        ValidateChannel(request.Channel, errors);

        var origin = request.Origin?.Trim() ?? string.Empty;
        if (origin.Length is < 3 or > 120)
        {
            errors.Add("origin must contain between 3 and 120 characters.");
        }

        var categories = NormalizeCategories(request.Categories);
        if (categories.Count is < 1 or > 12)
        {
            errors.Add("categories must contain between 1 and 12 values.");
        }

        if (categories.Any(category => category == "*" || !CategoryPattern.IsMatch(category)))
        {
            errors.Add("categories must contain only lowercase letters, numbers and underscores.");
        }

        if (categories.Count != categories.Distinct(StringComparer.Ordinal).Count())
        {
            errors.Add("categories cannot contain duplicates.");
        }

        if ((request.Evidence?.Trim().Length ?? 0) > 1000)
        {
            errors.Add("evidence cannot exceed 1000 characters.");
        }

        var consentedAt = request.ConsentedAt?.ToUniversalTime() ?? now;
        if (consentedAt > now.AddMinutes(5))
        {
            errors.Add("consentedAt cannot be in the future.");
        }

        if (request.ExpiresAt is not null
            && request.ExpiresAt.Value.ToUniversalTime() <= consentedAt)
        {
            errors.Add("expiresAt must be later than consentedAt.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateRevocation(
        string? channel,
        RevokeCommunicationConsentRequest request,
        DateTime now)
    {
        var errors = new List<string>();
        ValidateChannel(channel, errors);

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 3 or > 500)
        {
            errors.Add("reason must contain between 3 and 500 characters.");
        }

        var categories = NormalizeCategories(request.Categories);
        if (categories.Count > 12
            || categories.Any(category => !CategoryPattern.IsMatch(category)))
        {
            errors.Add("categories must contain at most 12 lowercase values using letters, numbers and underscores.");
        }

        var revokedAt = request.RevokedAt?.ToUniversalTime();
        if (revokedAt > now)
        {
            errors.Add("revokedAt cannot be in the future.");
        }

        return errors;
    }

    public static DateTime ResolveEffectiveRevokedAt(DateTime? requestedRevokedAt, DateTime now)
    {
        if (requestedRevokedAt?.ToUniversalTime() > now)
        {
            throw new ArgumentOutOfRangeException(
                nameof(requestedRevokedAt),
                "revokedAt cannot be in the future.");
        }

        return now;
    }

    public static bool IsValid(
        CommunicationConsentSnapshot? latestEvent,
        string? category,
        DateTime actionAt)
    {
        if (latestEvent is null || Normalize(latestEvent.EventType) != "granted")
        {
            return false;
        }

        var normalizedCategory = NormalizeCategory(category);
        return latestEvent.OccurredAt <= actionAt
            && (latestEvent.ExpiresAt is null || latestEvent.ExpiresAt > actionAt)
            && latestEvent.Categories
                .Select(NormalizeCategory)
                .Any(item => item == "*" || item == normalizedCategory);
    }

    public static string ResolveContactCategory(string? contactType) =>
        Normalize(contactType) switch
        {
            "outreach" => "initial_contact",
            "follow_up" or "meeting" => "follow_up",
            "inbound" => "inbound_reply",
            _ => "commercial_contact"
        };

    public static bool MatchesContactCategory(string? contactType, string? requestedCategory)
    {
        var requested = NormalizeCategory(requestedCategory);
        return string.IsNullOrEmpty(requested)
            || requested == ResolveContactCategory(contactType);
    }

    public static bool RequiresPersistedConsent(string? channel, string? contactType) =>
        Normalize(channel) == "whatsapp" && Normalize(contactType) != "inbound";

    public static IReadOnlyList<string> NormalizeCategories(IEnumerable<string>? categories) =>
        categories?
            .Select(NormalizeCategory)
            .Where(category => !string.IsNullOrEmpty(category))
            .ToArray()
        ?? [];

    public static string NormalizeCategory(string? value) =>
        Normalize(value).Replace('-', '_').Replace(' ', '_');

    public static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;

    private static void ValidateChannel(string? channel, ICollection<string> errors)
    {
        if (!Channels.Contains(Normalize(channel), StringComparer.Ordinal))
        {
            errors.Add($"channel must be one of: {string.Join(", ", Channels)}.");
        }
    }
}

public static class CommercialResponsePolicy
{
    public static readonly string[] ResponseTypes = ["positive", "negative", "no_response", "opt_out"];

    public static IReadOnlyList<string> Validate(RecordCommercialResponseRequest request, DateTime now)
    {
        var errors = new List<string>();
        var responseType = Normalize(request.ResponseType);
        var channel = Normalize(request.Channel);
        var summary = request.Summary?.Trim() ?? string.Empty;

        if (!ResponseTypes.Contains(responseType, StringComparer.Ordinal))
        {
            errors.Add($"responseType must be one of: {string.Join(", ", ResponseTypes)}.");
        }

        if (!CommercialConsentPolicy.Channels.Contains(channel, StringComparer.Ordinal))
        {
            errors.Add($"channel must be one of: {string.Join(", ", CommercialConsentPolicy.Channels)}.");
        }

        if (summary.Length is < 3 or > 500)
        {
            errors.Add("summary must contain between 3 and 500 characters.");
        }

        if (request.OccurredAt is not null
            && request.OccurredAt.Value.ToUniversalTime() > now.AddMinutes(5))
        {
            errors.Add("occurredAt cannot be in the future.");
        }

        return errors;
    }

    public static string? PipelineStatusFor(string? responseType) => Normalize(responseType) switch
    {
        "positive" => "interested",
        "negative" => "refused",
        "no_response" => "no_response",
        "opt_out" => "removed",
        _ => null
    };

    public static bool RequiresGlobalBlock(string? responseType) => Normalize(responseType) == "opt_out";

    private static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;
}

public static class CommercialTemplatePolicy
{
    public static readonly string[] TemplateTypes = ["initial_email", "follow_up", "proposal"];
    public static readonly string[] ReviewDecisions = ["approved", "rejected"];

    private static readonly string[] RequiredPlaceholders =
        [
            "{{business_name}}",
            "{{sender_name}}",
            "{{sender_company}}",
            "{{contact_reason}}",
            "{{opt_out_instructions}}"
        ];

    private static readonly string[] PreviewTemplateTypes = ["initial_email", "proposal"];

    private static readonly string[] UnsupportedClaims =
        [
            "resultado garantido",
            "resultados garantidos",
            "garantimos resultado",
            "garantimos vendas",
            "vendas garantidas",
            "lucro certo",
            "sem risco",
            "100% garantido",
            "guaranteed results",
            "risk free"
        ];

    private static readonly Regex WellFormedPlaceholder = new(
        "\\{\\{[a-z0-9_]+\\}\\}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    public static IReadOnlyList<string> ValidateTemplate(CreateCommercialTemplateRequest request)
    {
        var errors = new List<string>();
        var templateType = Normalize(request.TemplateType);
        var subject = request.SubjectTemplate?.Trim() ?? string.Empty;
        var body = request.BodyTemplate?.Trim() ?? string.Empty;

        if (!TemplateTypes.Contains(templateType, StringComparer.Ordinal))
        {
            errors.Add($"templateType must be one of: {string.Join(", ", TemplateTypes)}.");
        }

        if (subject.Length is < 3 or > 200)
        {
            errors.Add("subjectTemplate must contain between 3 and 200 characters.");
        }

        if (body.Length is < 20 or > 5000)
        {
            errors.Add("bodyTemplate must contain between 20 and 5000 characters.");
        }

        if (ContainsMalformedPlaceholder(subject))
        {
            errors.Add("subjectTemplate contains a malformed placeholder; use {{snake_case}} syntax.");
        }

        if (ContainsMalformedPlaceholder(body))
        {
            errors.Add("bodyTemplate contains a malformed placeholder; use {{snake_case}} syntax.");
        }

        foreach (var placeholder in RequiredPlaceholders)
        {
            if (!body.Contains(placeholder, StringComparison.Ordinal))
            {
                errors.Add($"bodyTemplate must include {placeholder}.");
            }
        }

        if (templateType == "proposal"
            && !body.Contains("{{proposal_summary}}", StringComparison.Ordinal))
        {
            errors.Add("proposal templates must include {{proposal_summary}}.");
        }

        if (PreviewTemplateTypes.Contains(templateType, StringComparer.Ordinal)
            && !body.Contains("{{preview_url}}", StringComparison.Ordinal))
        {
            errors.Add($"{templateType} templates must include the server-managed {{{{preview_url}}}} placeholder.");
        }

        if (PreviewTemplateTypes.Contains(templateType, StringComparer.Ordinal)
            && !body.Contains("{{whatsapp_invitation}}", StringComparison.Ordinal))
        {
            errors.Add($"{templateType} templates must include {{{{whatsapp_invitation}}}} for an optional WhatsApp invitation.");
        }

        if (ContainsUnsupportedClaim(subject) || ContainsUnsupportedClaim(body))
        {
            errors.Add("templates cannot contain unsupported promises or guaranteed-result claims.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateReview(ReviewCommercialTemplateRequest request)
    {
        var errors = new List<string>();
        if (!ReviewDecisions.Contains(Normalize(request.Decision), StringComparer.Ordinal))
        {
            errors.Add("decision must be approved or rejected.");
        }

        var reason = request.Reason?.Trim() ?? string.Empty;
        if (reason.Length is < 5 or > 500)
        {
            errors.Add("reason must contain between 5 and 500 characters.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateRender(
        string? templateType,
        RenderCommercialTemplateRequest request)
    {
        var errors = new List<string>();
        ValidateRenderValue(request.SenderName, "senderName", 2, 120, errors);
        ValidateRenderValue(request.SenderCompany, "senderCompany", 2, 160, errors);
        ValidateRenderValue(request.ContactReason, "contactReason", 5, 500, errors);
        ValidateRenderValue(request.OptOutInstructions, "optOutInstructions", 5, 300, errors);

        var optOut = NormalizeForClaims(request.OptOutInstructions);
        if (!(optOut.Contains("remov", StringComparison.Ordinal)
            || optOut.Contains("remoc", StringComparison.Ordinal)
            || optOut.Contains("nao receber", StringComparison.Ordinal)
            || optOut.Contains("encerrar", StringComparison.Ordinal)
            || optOut.Contains("cancel", StringComparison.Ordinal)
            || optOut.Contains("sair", StringComparison.Ordinal)))
        {
            errors.Add("optOutInstructions must clearly explain how to stop future contact.");
        }

        if (Normalize(templateType) == "proposal")
        {
            ValidateRenderValue(request.ProposalSummary, "proposalSummary", 5, 2000, errors);
        }

        if (!string.IsNullOrWhiteSpace(request.WhatsAppInvitation))
        {
            ValidateRenderValue(request.WhatsAppInvitation, "whatsAppInvitation", 5, 300, errors);
        }

        if (request.Variables is not null)
        {
            if (request.Variables.Count > 20)
            {
                errors.Add("variables cannot contain more than 20 values.");
            }

            foreach (var variable in request.Variables)
            {
                var normalizedKey = CommercialConsentPolicy.NormalizeCategory(variable.Key);
                if (IsServerManagedVariable(normalizedKey))
                {
                    errors.Add($"variable {normalizedKey} is server-managed and cannot be provided by the request.");
                    continue;
                }

                if (string.IsNullOrEmpty(normalizedKey) || normalizedKey.Length > 50)
                {
                    errors.Add("variable names must contain between 1 and 50 characters.");
                    break;
                }

                if ((variable.Value?.Trim().Length ?? 0) > 2000)
                {
                    errors.Add($"variable {normalizedKey} cannot exceed 2000 characters.");
                }
            }
        }

        var combined = string.Join(
            ' ',
            request.SenderName,
            request.SenderCompany,
            request.ContactReason,
            request.OptOutInstructions,
            request.ProposalSummary,
            request.WhatsAppInvitation);
        if (ContainsUnsupportedClaim(combined))
        {
            errors.Add("render values cannot contain unsupported promises or guaranteed-result claims.");
        }

        return errors;
    }

    public static bool CanRender(string? latestReviewDecision) =>
        Normalize(latestReviewDecision) == "approved";

    public static bool RequiresApprovedPreview(string subjectTemplate, string bodyTemplate) =>
        subjectTemplate.Contains("{{preview_url}}", StringComparison.OrdinalIgnoreCase)
        || bodyTemplate.Contains("{{preview_url}}", StringComparison.OrdinalIgnoreCase);

    public static bool IsServerManagedVariable(string? key) =>
        CommercialConsentPolicy.NormalizeCategory(key) == "preview_url";

    public static (string Subject, string Body) Render(
        string subjectTemplate,
        string bodyTemplate,
        string businessName,
        RenderCommercialTemplateRequest request,
        string? approvedPreviewUrl = null)
    {
        if (ContainsMalformedPlaceholder(subjectTemplate)
            || ContainsMalformedPlaceholder(bodyTemplate))
        {
            throw new InvalidOperationException("The approved template contains unresolved or malformed placeholders.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["business_name"] = businessName.Trim(),
            ["sender_name"] = request.SenderName.Trim(),
            ["sender_company"] = request.SenderCompany.Trim(),
            ["contact_reason"] = request.ContactReason.Trim(),
            ["opt_out_instructions"] = request.OptOutInstructions.Trim(),
            ["proposal_summary"] = request.ProposalSummary?.Trim() ?? string.Empty,
            ["whatsapp_invitation"] = request.WhatsAppInvitation?.Trim() ?? string.Empty
        };

        if (!string.IsNullOrWhiteSpace(approvedPreviewUrl))
        {
            values["preview_url"] = approvedPreviewUrl.Trim();
        }

        if (request.Variables is not null)
        {
            foreach (var variable in request.Variables)
            {
                var key = CommercialConsentPolicy.NormalizeCategory(variable.Key);
                if (IsServerManagedVariable(key))
                {
                    throw new InvalidOperationException(
                        $"The {key} variable is server-managed and cannot be provided by the request.");
                }

                if (!string.IsNullOrEmpty(key) && !values.ContainsKey(key))
                {
                    values[key] = variable.Value?.Trim() ?? string.Empty;
                }
            }
        }

        var subject = Replace(subjectTemplate, values);
        var body = Replace(bodyTemplate, values);
        if (ContainsPlaceholderMarker(subject) || ContainsPlaceholderMarker(body))
        {
            throw new InvalidOperationException("The approved template contains unresolved or malformed placeholders.");
        }

        if (ContainsUnsupportedClaim(subject) || ContainsUnsupportedClaim(body))
        {
            throw new InvalidOperationException("The rendered preview contains an unsupported promise.");
        }

        return (subject, body);
    }

    public static bool ContainsUnsupportedClaim(string? value)
    {
        var normalized = NormalizeForClaims(value);
        return UnsupportedClaims.Any(claim => normalized.Contains(claim, StringComparison.Ordinal));
    }

    private static string Replace(string template, IReadOnlyDictionary<string, string> values)
    {
        var rendered = template;
        foreach (var value in values)
        {
            rendered = rendered.Replace(
                $"{{{{{value.Key}}}}}",
                value.Value,
                StringComparison.Ordinal);
        }

        return rendered;
    }

    private static bool ContainsMalformedPlaceholder(string value)
    {
        var position = 0;
        while (position < value.Length)
        {
            var opening = value.IndexOf("{{", position, StringComparison.Ordinal);
            var closing = value.IndexOf("}}", position, StringComparison.Ordinal);
            if (closing >= 0 && (opening < 0 || closing < opening))
            {
                return true;
            }

            if (opening < 0)
            {
                return false;
            }

            var placeholder = WellFormedPlaceholder.Match(value, opening);
            if (!placeholder.Success || placeholder.Index != opening)
            {
                return true;
            }

            var placeholderEnd = placeholder.Index + placeholder.Length;
            if ((opening > 0 && value[opening - 1] == '{')
                || (placeholderEnd < value.Length && value[placeholderEnd] == '}'))
            {
                return true;
            }

            position = placeholderEnd;
        }

        return false;
    }

    private static bool ContainsPlaceholderMarker(string value) =>
        value.Contains("{{", StringComparison.Ordinal)
        || value.Contains("}}", StringComparison.Ordinal);

    private static void ValidateRenderValue(
        string? value,
        string field,
        int minimum,
        int maximum,
        ICollection<string> errors)
    {
        var length = value?.Trim().Length ?? 0;
        if (length < minimum || length > maximum)
        {
            errors.Add($"{field} must contain between {minimum} and {maximum} characters.");
        }
    }

    private static string NormalizeForClaims(string? value)
    {
        var normalized = Normalize(value).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        foreach (var character in normalized)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(character);
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string Normalize(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;
}

public static class CommercialOperationsRepository
{
    public static async Task<IResult> ListPipelineAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var businesses = new List<CommercialPipelineBuilder>();

        await using (var command = new NpgsqlCommand(
            """
            SELECT
                business.id,
                business.display_name,
                business.segment,
                business.city,
                business.state,
                latest.status,
                business.status = 'blocked' OR EXISTS (
                    SELECT 1
                    FROM blocklist_entries block
                    WHERE block.business_id = business.id
                )
            FROM businesses business
            JOIN LATERAL (
                SELECT status
                FROM commercial_pipeline_events event
                WHERE event.business_id = business.id
                ORDER BY event.occurred_at DESC, event.sequence_number DESC
                LIMIT 1
            ) latest ON true
            ORDER BY business.updated_at DESC, business.display_name;
            """,
            connection))
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                businesses.Add(new CommercialPipelineBuilder(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.GetString(5),
                    reader.GetBoolean(6)));
            }
        }

        var byBusinessId = businesses.ToDictionary(business => business.BusinessId);
        if (byBusinessId.Count > 0)
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT
                    id,
                    business_id,
                    status,
                    reason,
                    source,
                    actor,
                    human_decision_id,
                    occurred_at,
                    sequence_number
                FROM (
                    SELECT
                        event.*,
                        row_number() OVER (
                            PARTITION BY event.business_id
                            ORDER BY event.occurred_at DESC, event.sequence_number DESC
                        ) AS position
                    FROM commercial_pipeline_events event
                ) ranked
                WHERE position <= 100
                ORDER BY occurred_at DESC, sequence_number DESC;
                """,
                connection);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!byBusinessId.TryGetValue(reader.GetGuid(1), out var business))
                {
                    continue;
                }

                business.History.Add(ReadPipelineEvent(reader));
            }
        }

        return Results.Ok(new CommercialPipelineResponse(
            CommercialPipelinePolicy.Statuses,
            businesses.Select(business => business.Build()).ToArray()));
    }

    public static async Task<IResult> RecordPipelineEventAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        RecordCommercialPipelineEventRequest request,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var business = await FindBusinessAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken);
        if (business is null)
        {
            return BusinessNotFound(businessId);
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        var current = await ReadLatestPipelineAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        var errors = CommercialPipelinePolicy.ValidateTransition(
            current?.Status,
            request,
            now,
            current?.OccurredAt);
        if (errors.Count > 0)
        {
            return ValidationFailed("The commercial pipeline transition is invalid.", errors);
        }

        var occurredAt = request.OccurredAt?.ToUniversalTime() ?? now;
        HumanDecisionSnapshot? contactDecision = null;
        if (current is null)
        {
            contactDecision = await HumanDecisionRepository.ReadLatestAsync(
                connection,
                transaction,
                businessId,
                "contact",
                cancellationToken);
            if (!HumanDecisionPolicy.IsAuthorized(contactDecision, occurredAt))
            {
                return HumanDecisionRepository.ApprovalRequiredResult(
                    businessId,
                    "contact",
                    contactDecision);
            }
        }

        var pipelineEvent = await AppendPipelineEventAsync(
            connection,
            transaction,
            businessId,
            CommercialPipelinePolicy.Normalize(request.Status),
            request.Reason.Trim(),
            "manual_admin",
            actor,
            contactDecision?.Id,
            occurredAt,
            cancellationToken);
        await WriteAuditAsync(
            connection,
            transaction,
            businessId,
            "commercial_pipeline_event_recorded",
            pipelineEvent.Id,
            pipelineEvent.Status,
            actor,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/businesses/{businessId}/commercial-pipeline/{pipelineEvent.Id}",
            pipelineEvent);
    }

    public static async Task<IResult> ListConsentsAsync(
        IConfiguration configuration,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        if (await FindBusinessAsync(
            connection,
            transaction: null,
            businessId,
            lockForUpdate: false,
            cancellationToken) is null)
        {
            return BusinessNotFound(businessId);
        }

        var chronological = new List<CommunicationConsentEventResponse>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT
                id,
                channel,
                event_type,
                origin,
                categories,
                evidence,
                actor,
                occurred_at,
                expires_at,
                sequence_number
            FROM communication_consent_events
            WHERE business_id = @businessId
            ORDER BY occurred_at, sequence_number;
            """,
            connection))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                chronological.Add(ReadConsentEvent(reader));
            }
        }

        var active = ProjectActiveConsents(chronological, DateTime.UtcNow);
        return Results.Ok(new CommunicationConsentListResponse(
            businessId,
            active,
            chronological.AsEnumerable().Reverse().ToArray()));
    }

    public static async Task<IResult> ListAllConsentsAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var chronologicalByBusiness =
            new Dictionary<Guid, List<CommunicationConsentEventResponse>>();
        await using var command = new NpgsqlCommand(
            """
            SELECT
                business_id,
                id,
                channel,
                event_type,
                origin,
                categories,
                evidence,
                actor,
                occurred_at,
                expires_at,
                sequence_number
            FROM communication_consent_events
            ORDER BY business_id, occurred_at, sequence_number;
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var businessId = reader.GetGuid(0);
            if (!chronologicalByBusiness.TryGetValue(businessId, out var events))
            {
                events = [];
                chronologicalByBusiness[businessId] = events;
            }

            events.Add(new CommunicationConsentEventResponse(
                reader.GetGuid(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetFieldValue<string[]>(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                reader.GetString(7),
                reader.GetDateTime(8),
                reader.IsDBNull(9) ? null : reader.GetDateTime(9),
                reader.GetInt64(10)));
        }

        var evaluatedAt = DateTime.UtcNow;
        return Results.Ok(new CommunicationConsentOperationsResponse(
            chronologicalByBusiness
                .Select(item => new CommunicationConsentListResponse(
                    item.Key,
                    ProjectActiveConsents(item.Value, evaluatedAt),
                    item.Value.AsEnumerable().Reverse().Take(200).ToArray()))
                .OrderBy(item => item.BusinessId)
                .ToArray()));
    }

    public static async Task<IResult> GrantConsentAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        GrantCommunicationConsentRequest request,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = CommercialConsentPolicy.ValidateGrant(request, now);
        if (errors.Count > 0)
        {
            return ValidationFailed("The communication consent is invalid.", errors);
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (await FindBusinessAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken) is null)
        {
            return BusinessNotFound(businessId);
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        if (await IsCommerciallyClosedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return CommerciallyClosedResult(businessId);
        }

        var consent = await AppendConsentEventAsync(
            connection,
            transaction,
            businessId,
            CommercialConsentPolicy.Normalize(request.Channel),
            "granted",
            request.Origin.Trim(),
            CommercialConsentPolicy.NormalizeCategories(request.Categories),
            string.IsNullOrWhiteSpace(request.Evidence) ? null : request.Evidence.Trim(),
            actor,
            request.ConsentedAt?.ToUniversalTime() ?? now,
            request.ExpiresAt?.ToUniversalTime(),
            cancellationToken);
        await WriteAuditAsync(
            connection,
            transaction,
            businessId,
            "communication_consent_granted",
            consent.Id,
            consent.Channel,
            actor,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/businesses/{businessId}/communication-consents/{consent.Id}",
            consent);
    }

    public static async Task<IResult> RevokeConsentAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        string channel,
        RevokeCommunicationConsentRequest request,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = CommercialConsentPolicy.ValidateRevocation(channel, request, now);
        if (errors.Count > 0)
        {
            return ValidationFailed("The communication consent revocation is invalid.", errors);
        }

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (await FindBusinessAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken) is null)
        {
            return BusinessNotFound(businessId);
        }

        var categories = CommercialConsentPolicy.NormalizeCategories(request.Categories);
        if (categories.Count == 0)
        {
            categories = ["*"];
        }

        var consent = await AppendConsentEventAsync(
            connection,
            transaction,
            businessId,
            CommercialConsentPolicy.Normalize(channel),
            "revoked",
            "manual_revocation",
            categories,
            request.Reason.Trim(),
            actor,
            CommercialConsentPolicy.ResolveEffectiveRevokedAt(request.RevokedAt, now),
            expiresAt: null,
            cancellationToken);
        await WriteAuditAsync(
            connection,
            transaction,
            businessId,
            "communication_consent_revoked",
            consent.Id,
            consent.Channel,
            actor,
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return Results.Created(
            $"/businesses/{businessId}/communication-consents/{consent.Id}",
            consent);
    }

    public static async Task<bool> HasValidConsentAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string channel,
        string category,
        DateTime actionAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT event_type, occurred_at, expires_at, categories
            FROM communication_consent_events
            WHERE business_id = @businessId
              AND channel = @channel
              AND event_type IN ('granted', 'revoked')
              AND occurred_at <= @actionAt
              AND (@category = ANY(categories) OR '*' = ANY(categories))
            ORDER BY occurred_at DESC, sequence_number DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("channel", CommercialConsentPolicy.Normalize(channel));
        command.Parameters.AddWithValue("category", CommercialConsentPolicy.NormalizeCategory(category));
        command.Parameters.AddWithValue("actionAt", actionAt);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return false;
        }

        var snapshot = new CommunicationConsentSnapshot(
            reader.GetString(0),
            reader.GetFieldValue<string[]>(3),
            reader.GetDateTime(1),
            reader.IsDBNull(2) ? null : reader.GetDateTime(2));
        return CommercialConsentPolicy.IsValid(snapshot, category, actionAt);
    }

    public static async Task<string?> ReadCurrentPipelineStatusAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT status
            FROM commercial_pipeline_events
            WHERE business_id = @businessId
            ORDER BY occurred_at DESC, sequence_number DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        return await command.ExecuteScalarAsync(cancellationToken) as string;
    }

    public static async Task<bool> IsCommerciallyClosedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        var status = await ReadCurrentPipelineStatusAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        return CommercialPipelinePolicy.IsCommerciallyClosed(status);
    }

    public static IResult CommerciallyClosedResult(Guid businessId) =>
        Results.Conflict(new ApiError(
            "commercial_path_closed",
            "The refused or removed commercial path is closed for outbound actions.",
            new[]
            {
                "A refusal closes commercial operations immediately but is not a global opt-out.",
                $"Business id: {businessId}"
            }));

    public static async Task RecordInboundInitiativeAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string channel,
        string category,
        DateTime occurredAt,
        string actor,
        CancellationToken cancellationToken)
    {
        await AppendConsentEventAsync(
            connection,
            transaction,
            businessId,
            CommercialConsentPolicy.Normalize(channel),
            "inbound_initiated",
            "inbound_contact",
            [CommercialConsentPolicy.NormalizeCategory(category)],
            "The business initiated the conversation; this event is not an outbound opt-in.",
            actor,
            occurredAt,
            expiresAt: null,
            cancellationToken);
    }

    public static async Task<IResult> ListResponsesAsync(
        IConfiguration configuration,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        if (await FindBusinessAsync(
            connection,
            transaction: null,
            businessId,
            lockForUpdate: false,
            cancellationToken) is null)
        {
            return BusinessNotFound(businessId);
        }

        var responses = new List<CommercialResponseRecord>();
        await using var command = new NpgsqlCommand(
            """
            SELECT id, response_type, channel, summary, actor, occurred_at
            FROM commercial_responses
            WHERE business_id = @businessId
            ORDER BY occurred_at DESC, id DESC
            LIMIT 200;
            """,
            connection);
        command.Parameters.AddWithValue("businessId", businessId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var responseType = reader.GetString(1);
            responses.Add(new CommercialResponseRecord(
                reader.GetGuid(0),
                businessId,
                responseType,
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetDateTime(5),
                CommercialResponsePolicy.PipelineStatusFor(responseType),
                CommercialResponsePolicy.RequiresGlobalBlock(responseType)));
        }

        return Results.Ok(responses);
    }

    public static async Task<IResult> ListAllResponsesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var byBusiness = new Dictionary<Guid, List<CommercialResponseRecord>>();
        await using var command = new NpgsqlCommand(
            """
            SELECT id, business_id, response_type, channel, summary, actor, occurred_at
            FROM (
                SELECT
                    response.*,
                    row_number() OVER (
                        PARTITION BY response.business_id
                        ORDER BY response.occurred_at DESC, response.id DESC
                    ) AS position
                FROM commercial_responses response
            ) ranked
            WHERE position <= 200
            ORDER BY business_id, occurred_at DESC, id DESC;
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var businessId = reader.GetGuid(1);
            if (!byBusiness.TryGetValue(businessId, out var responses))
            {
                responses = [];
                byBusiness[businessId] = responses;
            }

            var responseType = reader.GetString(2);
            responses.Add(new CommercialResponseRecord(
                reader.GetGuid(0),
                businessId,
                responseType,
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetDateTime(6),
                CommercialResponsePolicy.PipelineStatusFor(responseType),
                CommercialResponsePolicy.RequiresGlobalBlock(responseType)));
        }

        return Results.Ok(new CommercialResponsesResponse(
            byBusiness
                .Select(item => new BusinessCommercialResponsesResponse(item.Key, item.Value))
                .OrderBy(item => item.BusinessId)
                .ToArray()));
    }

    public static async Task<IResult> RecordResponseAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        RecordCommercialResponseRequest request,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = CommercialResponsePolicy.Validate(request, now);
        if (errors.Count > 0)
        {
            return ValidationFailed("The commercial response is invalid.", errors);
        }

        var responseType = CommercialPipelinePolicy.Normalize(request.ResponseType);
        var channel = CommercialConsentPolicy.Normalize(request.Channel);
        var occurredAt = request.OccurredAt?.ToUniversalTime() ?? now;
        var targetStatus = CommercialResponsePolicy.PipelineStatusFor(responseType)!;
        var appliesGlobalBlock = CommercialResponsePolicy.RequiresGlobalBlock(responseType);

        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        if (await FindBusinessAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken) is null)
        {
            return BusinessNotFound(businessId);
        }

        var alreadyBlocked = await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        if (alreadyBlocked && !appliesGlobalBlock)
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        var current = await ReadLatestPipelineAsync(
            connection,
            transaction,
            businessId,
            cancellationToken);
        if (current is null && !appliesGlobalBlock)
        {
            return Results.Conflict(new ApiError(
                "commercial_pipeline_required",
                "The response cannot be recorded before the approved commercial pipeline entry exists.",
                new[] { $"Business id: {businessId}" }));
        }

        if (current is not null
            && current.Status != targetStatus)
        {
            var transitionErrors = CommercialPipelinePolicy.ValidateTransition(
                current.Status,
                new RecordCommercialPipelineEventRequest(targetStatus, request.Summary, occurredAt),
                now,
                current.OccurredAt);
            if (transitionErrors.Count > 0)
            {
                return ValidationFailed(
                    "The response is incompatible with the current commercial pipeline status.",
                    transitionErrors);
            }
        }

        var responseId = Guid.NewGuid();
        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO commercial_responses (
                id,
                business_id,
                response_type,
                channel,
                summary,
                actor,
                occurred_at
            )
            VALUES (
                @id,
                @businessId,
                @responseType,
                @channel,
                @summary,
                @actor,
                @occurredAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", responseId);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("responseType", responseType);
            command.Parameters.AddWithValue("channel", channel);
            command.Parameters.AddWithValue("summary", request.Summary.Trim());
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var pipelineOccurredAt = occurredAt;
        if (appliesGlobalBlock)
        {
            pipelineOccurredAt = current is not null && current.OccurredAt >= now
                ? current.OccurredAt.AddMilliseconds(1)
                : now;
            var block = await ContactOperationsRepository.ApplyBlockAsync(
                configuration,
                connection,
                transaction,
                businessId,
                $"Opt-out registrado via {channel}: {request.Summary.Trim()}",
                "commercial_opt_out",
                actor,
                now,
                cancellationToken);
            if (block is null)
            {
                return BusinessNotFound(businessId);
            }

            await RevokeAllConsentChannelsAsync(
                connection,
                transaction,
                businessId,
                channel,
                request.Summary.Trim(),
                now,
                actor,
                cancellationToken);
        }

        if (current is not null && current.Status != targetStatus)
        {
            await AppendPipelineEventAsync(
                connection,
                transaction,
                businessId,
                targetStatus,
                request.Summary.Trim(),
                "commercial_response",
                actor,
                humanDecisionId: null,
                pipelineOccurredAt,
                cancellationToken);
        }

        await WriteAuditAsync(
            connection,
            transaction,
            businessId,
            "commercial_response_recorded",
            responseId,
            responseType,
            actor,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Created(
            $"/businesses/{businessId}/commercial-responses/{responseId}",
            new CommercialResponseRecord(
                responseId,
                businessId,
                responseType,
                channel,
                request.Summary.Trim(),
                actor,
                occurredAt,
                current is null && appliesGlobalBlock ? null : targetStatus,
                appliesGlobalBlock));
    }

    public static async Task<IResult> ListTemplatesAsync(
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        var templates = new List<CommercialTemplateResponse>();
        await using var command = new NpgsqlCommand(
            """
            SELECT
                template.id,
                template.template_type,
                template.version,
                template.subject_template,
                template.body_template,
                template.actor,
                template.created_at,
                review.id,
                review.decision,
                review.reason,
                review.actor,
                review.reviewed_at
            FROM commercial_message_templates template
            LEFT JOIN LATERAL (
                SELECT id, decision, reason, actor, reviewed_at
                FROM commercial_template_reviews review
                WHERE review.template_id = template.id
                ORDER BY review.reviewed_at DESC, review.id DESC
                LIMIT 1
            ) review ON true
            ORDER BY template.template_type, template.version DESC;
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            templates.Add(ReadTemplate(reader));
        }

        return Results.Ok(templates);
    }

    public static async Task<IResult> CreateTemplateAsync(
        HttpContext context,
        IConfiguration configuration,
        CreateCommercialTemplateRequest request,
        CancellationToken cancellationToken)
    {
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = CommercialTemplatePolicy.ValidateTemplate(request);
        if (errors.Count > 0)
        {
            return ValidationFailed("The commercial message template is invalid.", errors);
        }

        var templateType = CommercialPipelinePolicy.Normalize(request.TemplateType);
        var templateId = Guid.NewGuid();
        var createdAt = DateTime.UtcNow;
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        await using (var command = new NpgsqlCommand(
            "LOCK TABLE commercial_message_templates IN SHARE ROW EXCLUSIVE MODE;",
            connection,
            transaction))
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        int version;
        await using (var command = new NpgsqlCommand(
            """
            SELECT COALESCE(max(version), 0) + 1
            FROM commercial_message_templates
            WHERE template_type = @templateType;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("templateType", templateType);
            version = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 1);
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO commercial_message_templates (
                id,
                template_type,
                version,
                subject_template,
                body_template,
                actor,
                created_at
            )
            VALUES (
                @id,
                @templateType,
                @version,
                @subjectTemplate,
                @bodyTemplate,
                @actor,
                @createdAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", templateId);
            command.Parameters.AddWithValue("templateType", templateType);
            command.Parameters.AddWithValue("version", version);
            command.Parameters.AddWithValue("subjectTemplate", request.SubjectTemplate.Trim());
            command.Parameters.AddWithValue("bodyTemplate", request.BodyTemplate.Trim());
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("createdAt", createdAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteTemplateAuditAsync(
            connection,
            transaction,
            templateId,
            "commercial_template_version_created",
            templateType,
            actor,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Created(
            $"/commercial-templates/{templateId}",
            new CommercialTemplateResponse(
                templateId,
                templateType,
                version,
                request.SubjectTemplate.Trim(),
                request.BodyTemplate.Trim(),
                actor,
                createdAt,
                LatestReview: null));
    }

    public static async Task<IResult> ReviewTemplateAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid templateId,
        ReviewCommercialTemplateRequest request,
        CancellationToken cancellationToken)
    {
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        var errors = CommercialTemplatePolicy.ValidateReview(request);
        if (errors.Count > 0)
        {
            return ValidationFailed("The commercial template review is invalid.", errors);
        }

        var reviewedAt = DateTime.UtcNow;
        var reviewId = Guid.NewGuid();
        var decision = CommercialPipelinePolicy.Normalize(request.Decision);
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        CreateCommercialTemplateRequest? templateDefinition;
        await using (var command = new NpgsqlCommand(
            """
            SELECT template_type, subject_template, body_template
            FROM commercial_message_templates
            WHERE id = @templateId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("templateId", templateId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            templateDefinition = await reader.ReadAsync(cancellationToken)
                ? new CreateCommercialTemplateRequest(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2))
                : null;
        }

        if (templateDefinition is null)
        {
            return Results.NotFound(new ApiError(
                "commercial_template_not_found",
                "No commercial template was found for the provided id.",
                new[] { $"Template id: {templateId}" }));
        }

        if (decision == "approved")
        {
            var complianceErrors = CommercialTemplatePolicy.ValidateTemplate(templateDefinition);
            if (complianceErrors.Count > 0)
            {
                return Results.Conflict(new ApiError(
                    "commercial_template_policy_outdated",
                    "This historical template cannot be approved under the current commercial policy.",
                    complianceErrors));
            }
        }

        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO commercial_template_reviews (
                id,
                template_id,
                decision,
                reason,
                actor,
                reviewed_at
            )
            VALUES (
                @id,
                @templateId,
                @decision,
                @reason,
                @actor,
                @reviewedAt
            );
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", reviewId);
            command.Parameters.AddWithValue("templateId", templateId);
            command.Parameters.AddWithValue("decision", decision);
            command.Parameters.AddWithValue("reason", request.Reason.Trim());
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.AddWithValue("reviewedAt", reviewedAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await WriteTemplateAuditAsync(
            connection,
            transaction,
            templateId,
            "commercial_template_reviewed",
            decision,
            actor,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Created(
            $"/commercial-templates/{templateId}/reviews/{reviewId}",
            new CommercialTemplateReviewResponse(
                reviewId,
                decision,
                request.Reason.Trim(),
                actor,
                reviewedAt));
    }

    public static async Task<IResult> RenderTemplateAsync(
        HttpContext context,
        IConfiguration configuration,
        Guid businessId,
        Guid templateId,
        RenderCommercialTemplateRequest request,
        CancellationToken cancellationToken)
    {
        var actor = AuthenticatedActorPolicy.Resolve(context, configuration);
        await using var connection = await DatabaseConnection.OpenAsync(configuration, cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var business = await FindBusinessAsync(
            connection,
            transaction,
            businessId,
            lockForUpdate: true,
            cancellationToken);
        if (business is null)
        {
            return BusinessNotFound(businessId);
        }

        if (await ContactOperationsRepository.IsBlockedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return ContactOperationsRepository.BlockedResult(businessId);
        }

        if (await IsCommerciallyClosedAsync(
            connection,
            transaction,
            businessId,
            cancellationToken))
        {
            return CommerciallyClosedResult(businessId);
        }

        CommercialTemplateResponse? template;
        await using (var command = new NpgsqlCommand(
            """
            SELECT
                template.id,
                template.template_type,
                template.version,
                template.subject_template,
                template.body_template,
                template.actor,
                template.created_at,
                review.id,
                review.decision,
                review.reason,
                review.actor,
                review.reviewed_at
            FROM commercial_message_templates template
            LEFT JOIN LATERAL (
                SELECT id, decision, reason, actor, reviewed_at
                FROM commercial_template_reviews review
                WHERE review.template_id = template.id
                ORDER BY review.reviewed_at DESC, review.id DESC
                LIMIT 1
            ) review ON true
            WHERE template.id = @templateId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("templateId", templateId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            template = await reader.ReadAsync(cancellationToken) ? ReadTemplate(reader) : null;
        }

        if (template is null)
        {
            return Results.NotFound(new ApiError(
                "commercial_template_not_found",
                "No commercial template was found for the provided id.",
                new[] { $"Template id: {templateId}" }));
        }

        var complianceErrors = CommercialTemplatePolicy.ValidateTemplate(
            new CreateCommercialTemplateRequest(
                template.TemplateType,
                template.SubjectTemplate,
                template.BodyTemplate));
        if (complianceErrors.Count > 0)
        {
            return Results.Conflict(new ApiError(
                "commercial_template_policy_outdated",
                "This historical template cannot be rendered under the current commercial policy.",
                complianceErrors));
        }

        if (!CommercialTemplatePolicy.CanRender(template.LatestReview?.Decision))
        {
            return Results.Conflict(new ApiError(
                "commercial_template_approval_required",
                "Only a template whose latest persisted review is approved can be rendered.",
                new[] { $"Latest review: {template.LatestReview?.Decision ?? "pending"}" }));
        }

        var errors = CommercialTemplatePolicy.ValidateRender(template.TemplateType, request);
        if (errors.Count > 0)
        {
            return ValidationFailed("The commercial template preview values are invalid.", errors);
        }

        string? approvedPreviewUrl = null;
        if (CommercialTemplatePolicy.RequiresApprovedPreview(
            template.SubjectTemplate,
            template.BodyTemplate))
        {
            approvedPreviewUrl = await FindApprovedPreviewUrlAsync(
                configuration,
                connection,
                transaction,
                businessId,
                DateTime.UtcNow,
                cancellationToken);
            if (approvedPreviewUrl is null)
            {
                return Results.Conflict(new ApiError(
                    "approved_preview_required",
                    "This template requires a current approved preview for the business.",
                    new[]
                    {
                        "The preview_url value is derived by the server and cannot be supplied by the request.",
                        $"Business id: {businessId}"
                    }));
            }
        }

        (string Subject, string Body) rendered;
        try
        {
            rendered = CommercialTemplatePolicy.Render(
                template.SubjectTemplate,
                template.BodyTemplate,
                business.DisplayName,
                request,
                approvedPreviewUrl);
        }
        catch (InvalidOperationException exception)
        {
            return Results.Conflict(new ApiError(
                "commercial_template_cannot_render",
                "The approved template cannot be safely rendered.",
                new[] { exception.Message }));
        }

        await WriteTemplateAuditAsync(
            connection,
            transaction,
            templateId,
            "commercial_template_preview_rendered",
            businessId.ToString(),
            actor,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Results.Ok(new RenderedCommercialTemplateResponse(
            templateId,
            businessId,
            template.TemplateType,
            template.Version,
            rendered.Subject,
            rendered.Body,
            PreviewOnly: true,
            ExternallySent: false));
    }

    private static async Task<string?> FindApprovedPreviewUrlAsync(
        IConfiguration configuration,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        DateTime evaluatedAt,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT token
            FROM previews
            WHERE business_id = @businessId
              AND status = 'approved'
              AND expires_at > @evaluatedAt
            ORDER BY version DESC, created_at DESC, id DESC
            LIMIT 1;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("evaluatedAt", evaluatedAt);
        var token = await command.ExecuteScalarAsync(cancellationToken) as string;
        return token is null
            ? null
            : $"{PreviewRepository.GetPublicBaseUrl(configuration)}/preview/{token}";
    }

    private static async Task<CommercialPipelineEventResponse> AppendPipelineEventAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string status,
        string reason,
        string source,
        string actor,
        Guid? humanDecisionId,
        DateTime occurredAt,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        long sequenceNumber;
        await using (var command = new NpgsqlCommand(
            """
            INSERT INTO commercial_pipeline_events (
                id,
                business_id,
                status,
                reason,
                source,
                actor,
                human_decision_id,
                occurred_at
            )
            VALUES (
                @id,
                @businessId,
                @status,
                @reason,
                @source,
                @actor,
                @humanDecisionId,
                @occurredAt
            )
            RETURNING sequence_number;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("status", status);
            command.Parameters.AddWithValue("reason", reason);
            command.Parameters.AddWithValue("source", source);
            command.Parameters.AddWithValue("actor", actor);
            command.Parameters.Add("humanDecisionId", NpgsqlDbType.Uuid).Value =
                humanDecisionId is null ? DBNull.Value : humanDecisionId.Value;
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            sequenceNumber = Convert.ToInt64(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture);
        }

        await using (var command = new NpgsqlCommand(
            """
            UPDATE businesses
            SET updated_at = GREATEST(updated_at, @occurredAt)
            WHERE id = @businessId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            command.Parameters.AddWithValue("occurredAt", occurredAt);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return new CommercialPipelineEventResponse(
            id,
            status,
            reason,
            source,
            actor,
            humanDecisionId,
            occurredAt,
            sequenceNumber);
    }

    private static async Task<CommunicationConsentEventResponse> AppendConsentEventAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string channel,
        string eventType,
        string origin,
        IReadOnlyList<string> categories,
        string? evidence,
        string actor,
        DateTime occurredAt,
        DateTime? expiresAt,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        var categoryArray = categories.ToArray();
        long sequenceNumber;
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO communication_consent_events (
                id,
                business_id,
                channel,
                event_type,
                origin,
                categories,
                evidence,
                actor,
                occurred_at,
                expires_at
            )
            VALUES (
                @id,
                @businessId,
                @channel,
                @eventType,
                @origin,
                @categories,
                @evidence,
                @actor,
                @occurredAt,
                @expiresAt
            )
            RETURNING sequence_number;
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("channel", channel);
        command.Parameters.AddWithValue("eventType", eventType);
        command.Parameters.AddWithValue("origin", origin);
        command.Parameters.AddWithValue("categories", categoryArray);
        command.Parameters.Add("evidence", NpgsqlDbType.Text).Value =
            evidence is null ? DBNull.Value : evidence;
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("occurredAt", occurredAt);
        command.Parameters.Add("expiresAt", NpgsqlDbType.TimestampTz).Value =
            expiresAt is null ? DBNull.Value : expiresAt.Value;
        sequenceNumber = Convert.ToInt64(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);

        return new CommunicationConsentEventResponse(
            id,
            channel,
            eventType,
            origin,
            categoryArray,
            evidence,
            actor,
            occurredAt,
            expiresAt,
            sequenceNumber);
    }

    private static async Task<CommercialPipelineEventResponse?> ReadLatestPipelineAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT id, status, reason, source, actor, human_decision_id, occurred_at, sequence_number
            FROM commercial_pipeline_events
            WHERE business_id = @businessId
            ORDER BY occurred_at DESC, sequence_number DESC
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

        return new CommercialPipelineEventResponse(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetGuid(5),
            reader.GetDateTime(6),
            reader.GetInt64(7));
    }

    private static async Task RevokeAllConsentChannelsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string responseChannel,
        string reason,
        DateTime revokedAt,
        string actor,
        CancellationToken cancellationToken)
    {
        var channels = new HashSet<string>(StringComparer.Ordinal) { responseChannel };
        await using (var command = new NpgsqlCommand(
            """
            SELECT DISTINCT channel
            FROM communication_consent_events
            WHERE business_id = @businessId;
            """,
            connection,
            transaction))
        {
            command.Parameters.AddWithValue("businessId", businessId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                channels.Add(reader.GetString(0));
            }
        }

        foreach (var channel in channels)
        {
            await AppendConsentEventAsync(
                connection,
                transaction,
                businessId,
                channel,
                "revoked",
                "commercial_opt_out",
                ["*"],
                reason,
                actor,
                revokedAt,
                expiresAt: null,
                cancellationToken);
        }
    }

    private static IReadOnlyList<ActiveCommunicationConsentResponse> ProjectActiveConsents(
        IEnumerable<CommunicationConsentEventResponse> chronological,
        DateTime now)
    {
        var active = new Dictionary<(string Channel, string Category), ActiveCommunicationConsentResponse>();
        foreach (var consentEvent in chronological)
        {
            if (consentEvent.OccurredAt > now)
            {
                continue;
            }

            if (consentEvent.EventType == "inbound_initiated")
            {
                continue;
            }

            if (consentEvent.EventType == "revoked")
            {
                if (consentEvent.Categories.Contains("*", StringComparer.Ordinal))
                {
                    foreach (var key in active.Keys
                        .Where(key => key.Channel == consentEvent.Channel)
                        .ToArray())
                    {
                        active.Remove(key);
                    }
                }
                else
                {
                    foreach (var category in consentEvent.Categories)
                    {
                        active.Remove((consentEvent.Channel, category));
                    }
                }

                continue;
            }

            foreach (var category in consentEvent.Categories)
            {
                active[(consentEvent.Channel, category)] = new ActiveCommunicationConsentResponse(
                    consentEvent.Channel,
                    category,
                    consentEvent.Origin,
                    consentEvent.OccurredAt,
                    consentEvent.ExpiresAt);
            }
        }

        return active.Values
            .Where(consent => consent.ExpiresAt is null || consent.ExpiresAt > now)
            .OrderBy(consent => consent.Channel, StringComparer.Ordinal)
            .ThenBy(consent => consent.Category, StringComparer.Ordinal)
            .ToArray();
    }

    private static CommercialPipelineEventResponse ReadPipelineEvent(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetGuid(6),
            reader.GetDateTime(7),
            reader.GetInt64(8));

    private static CommunicationConsentEventResponse ReadConsentEvent(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetFieldValue<string[]>(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.GetString(6),
            reader.GetDateTime(7),
            reader.IsDBNull(8) ? null : reader.GetDateTime(8),
            reader.GetInt64(9));

    private static CommercialTemplateResponse ReadTemplate(NpgsqlDataReader reader) =>
        new(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetInt32(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetDateTime(6),
            reader.IsDBNull(7)
                ? null
                : new CommercialTemplateReviewResponse(
                    reader.GetGuid(7),
                    reader.GetString(8),
                    reader.GetString(9),
                    reader.GetString(10),
                    reader.GetDateTime(11)));

    private static async Task<CommercialBusiness?> FindBusinessAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid businessId,
        bool lockForUpdate,
        CancellationToken cancellationToken)
    {
        var sql =
            """
            SELECT id, display_name
            FROM businesses
            WHERE id = @businessId
            """
            + (lockForUpdate ? " FOR UPDATE;" : ";");
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("businessId", businessId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new CommercialBusiness(reader.GetGuid(0), reader.GetString(1))
            : null;
    }

    private static async Task WriteAuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid businessId,
        string action,
        Guid eventId,
        string value,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'business',
                @businessId,
                @action,
                @actor,
                jsonb_build_object('event_id', @eventId, 'value', @value)
            );
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("businessId", businessId);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("eventId", eventId);
        command.Parameters.AddWithValue("value", value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task WriteTemplateAuditAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid templateId,
        string action,
        string value,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO audit_logs (id, entity_type, entity_id, action, actor, details)
            VALUES (
                @id,
                'commercial_template',
                @templateId,
                @action,
                @actor,
                jsonb_build_object('value', @value)
            );
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("id", Guid.NewGuid());
        command.Parameters.AddWithValue("templateId", templateId);
        command.Parameters.AddWithValue("action", action);
        command.Parameters.AddWithValue("actor", actor);
        command.Parameters.AddWithValue("value", value);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static IResult ValidationFailed(string message, IReadOnlyList<string> errors) =>
        Results.BadRequest(new ApiError("validation_failed", message, errors));

    private static IResult BusinessNotFound(Guid businessId) =>
        Results.NotFound(new ApiError(
            "business_not_found",
            "No business was found for the provided id.",
            new[] { $"Business id: {businessId}" }));

    private sealed record CommercialBusiness(Guid Id, string DisplayName);

    private sealed class CommercialPipelineBuilder
    {
        public CommercialPipelineBuilder(
            Guid businessId,
            string businessName,
            string segment,
            string city,
            string state,
            string currentStatus,
            bool isBlocked)
        {
            BusinessId = businessId;
            BusinessName = businessName;
            Segment = segment;
            City = city;
            State = state;
            CurrentStatus = currentStatus;
            IsBlocked = isBlocked;
        }

        public Guid BusinessId { get; }
        public string BusinessName { get; }
        public string Segment { get; }
        public string City { get; }
        public string State { get; }
        public string CurrentStatus { get; }
        public bool IsBlocked { get; }
        public List<CommercialPipelineEventResponse> History { get; } = new();

        public CommercialPipelineBusinessResponse Build() =>
            new(
                BusinessId,
                BusinessName,
                Segment,
                City,
                State,
                CurrentStatus,
                IsBlocked,
                History);
    }
}
