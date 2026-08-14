using Xunit;

public sealed class CommercialOperationPolicyTests
{
    private static readonly DateTime Now =
        new(2026, 8, 13, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void PipelineExposesOnlyReviewedCommercialStatuses()
    {
        Assert.Equal(
            ["approved", "contacted", "interested", "refused", "no_response", "removed", "converted"],
            CommercialPipelinePolicy.Statuses);
    }

    [Fact]
    public void PipelineEntryMustStartApproved()
    {
        var errors = CommercialPipelinePolicy.ValidateTransition(
            currentStatus: null,
            new RecordCommercialPipelineEventRequest("contacted", "Contato revisado."),
            Now);

        Assert.Contains("the first pipeline status must be approved.", errors);
    }

    [Fact]
    public void ApprovedEntryCanMoveToContacted()
    {
        var errors = CommercialPipelinePolicy.ValidateTransition(
            "approved",
            new RecordCommercialPipelineEventRequest("contacted", "Contato registrado.", Now),
            Now,
            Now.AddMinutes(-1));

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("removed", "contacted")]
    [InlineData("converted", "interested")]
    [InlineData("contacted", "converted")]
    public void PipelineRejectsUnsupportedTransitions(string current, string requested)
    {
        var errors = CommercialPipelinePolicy.ValidateTransition(
            current,
            new RecordCommercialPipelineEventRequest(requested, "Mudança indevida."),
            Now);

        Assert.Contains(errors, error => error.Contains("is not allowed"));
    }

    [Fact]
    public void HistoricalPipelineEventCannotRewriteCurrentProjection()
    {
        var errors = CommercialPipelinePolicy.ValidateTransition(
            "approved",
            new RecordCommercialPipelineEventRequest("contacted", "Registro antigo.", Now.AddMinutes(-2)),
            Now,
            Now.AddMinutes(-1));

        Assert.Contains("occurredAt cannot precede the latest pipeline event.", errors);
    }

    [Fact]
    public void ConsentRequiresOriginAndCategories()
    {
        var errors = CommercialConsentPolicy.ValidateGrant(
            new GrantCommunicationConsentRequest("whatsapp", "", []),
            Now);

        Assert.Contains(errors, error => error.StartsWith("origin must"));
        Assert.Contains(errors, error => error.StartsWith("categories must contain"));
    }

    [Fact]
    public void PersistedGrantIsValidOnlyForItsChannelCategoryAndDate()
    {
        var consent = new CommunicationConsentSnapshot(
            "granted",
            ["initial_contact"],
            Now.AddMinutes(-5),
            Now.AddHours(1));

        Assert.True(CommercialConsentPolicy.IsValid(consent, "initial_contact", Now));
        Assert.False(CommercialConsentPolicy.IsValid(consent, "follow_up", Now));
        Assert.False(CommercialConsentPolicy.IsValid(consent, "initial_contact", Now.AddHours(2)));
    }

    [Theory]
    [InlineData("revoked")]
    [InlineData("inbound_initiated")]
    public void RevocationAndInboundInitiativeAreNotOutboundConsent(string eventType)
    {
        var consent = new CommunicationConsentSnapshot(
            eventType,
            ["initial_contact"],
            Now.AddMinutes(-1));

        Assert.False(CommercialConsentPolicy.IsValid(consent, "initial_contact", Now));
    }

    [Fact]
    public void BackdatedRevocationTakesEffectAtServerTime()
    {
        var requestedRevokedAt = Now.AddDays(-30);

        var effectiveRevokedAt = CommercialConsentPolicy.ResolveEffectiveRevokedAt(
            requestedRevokedAt,
            Now);

        Assert.Equal(Now, effectiveRevokedAt);
        Assert.Empty(CommercialConsentPolicy.ValidateRevocation(
            "whatsapp",
            new RevokeCommunicationConsentRequest(
                "Revogação solicitada pelo contato.",
                ["initial_contact"],
                requestedRevokedAt),
            Now));
    }

    [Fact]
    public void FutureRevocationTimestampIsRejected()
    {
        var requestedRevokedAt = Now.AddTicks(1);
        var request = new RevokeCommunicationConsentRequest(
            "Revogação solicitada pelo contato.",
            ["initial_contact"],
            requestedRevokedAt);

        var errors = CommercialConsentPolicy.ValidateRevocation("whatsapp", request, Now);

        Assert.Contains("revokedAt cannot be in the future.", errors);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CommercialConsentPolicy.ResolveEffectiveRevokedAt(requestedRevokedAt, Now));
    }

    [Fact]
    public void InboundContactHasASeparateEvidenceCategory()
    {
        Assert.Equal(
            "inbound_reply",
            CommercialConsentPolicy.ResolveContactCategory("inbound"));
    }

    [Theory]
    [InlineData("outreach", "initial_contact", true)]
    [InlineData("outreach", "follow_up", false)]
    [InlineData("meeting", "follow_up", true)]
    [InlineData("inbound", "inbound_reply", true)]
    [InlineData("note", null, true)]
    public void ContactConsentCategoryIsDerivedAndExplicitValuesMustMatch(
        string contactType,
        string? requestedCategory,
        bool expected)
    {
        Assert.Equal(
            expected,
            CommercialConsentPolicy.MatchesContactCategory(contactType, requestedCategory));
    }

    [Theory]
    [InlineData("whatsapp", "outreach", true)]
    [InlineData("whatsapp", "follow_up", true)]
    [InlineData("whatsapp", "inbound", false)]
    [InlineData("email", "outreach", false)]
    public void OutboundWhatsAppRequiresPersistedConsentIndependentlyOfRequestFlags(
        string channel,
        string contactType,
        bool expected)
    {
        Assert.Equal(
            expected,
            CommercialConsentPolicy.RequiresPersistedConsent(channel, contactType));
    }

    [Theory]
    [InlineData("positive", "interested", false)]
    [InlineData("negative", "refused", false)]
    [InlineData("no_response", "no_response", false)]
    [InlineData("opt_out", "removed", true)]
    public void CommercialResponsesHaveExplicitPipelineEffects(
        string responseType,
        string expectedStatus,
        bool expectedBlock)
    {
        Assert.Equal(expectedStatus, CommercialResponsePolicy.PipelineStatusFor(responseType));
        Assert.Equal(expectedBlock, CommercialResponsePolicy.RequiresGlobalBlock(responseType));
    }

    [Theory]
    [InlineData("refused", true)]
    [InlineData("removed", true)]
    [InlineData("interested", false)]
    [InlineData(null, false)]
    public void RefusalAndRemovalCloseCommercialActionsWithoutChangingOptOutSemantics(
        string? status,
        bool expected)
    {
        Assert.Equal(expected, CommercialPipelinePolicy.IsCommerciallyClosed(status));
        Assert.False(CommercialResponsePolicy.RequiresGlobalBlock("negative"));
        Assert.True(CommercialResponsePolicy.RequiresGlobalBlock("opt_out"));
    }

    [Fact]
    public void TemplateMustContainIdentityReasonAndRemovalPlaceholders()
    {
        var errors = CommercialTemplatePolicy.ValidateTemplate(
            new CreateCommercialTemplateRequest(
                "initial_email",
                "Contato inicial",
                "Olá {{business_name}}, temos uma ideia para você."));

        Assert.Contains(errors, error => error.Contains("{{sender_name}}"));
        Assert.Contains(errors, error => error.Contains("{{sender_company}}"));
        Assert.Contains(errors, error => error.Contains("{{contact_reason}}"));
        Assert.Contains(errors, error => error.Contains("{{opt_out_instructions}}"));
    }

    [Theory]
    [InlineData("{{contact-phone}}")]
    [InlineData("{{field.name}}")]
    [InlineData("{{ missing }}")]
    [InlineData("{{unfinished")]
    [InlineData("stray}}")]
    [InlineData("{{{nested}}}")]
    [InlineData("{{field_name}}}")]
    public void TemplateRejectsMalformedPlaceholderSyntax(string malformedPlaceholder)
    {
        var errors = CommercialTemplatePolicy.ValidateTemplate(
            ValidTemplate() with
            {
                BodyTemplate = ValidTemplate().BodyTemplate + " " + malformedPlaceholder
            });

        Assert.Contains(errors, error => error.Contains("malformed placeholder"));
    }

    [Theory]
    [InlineData("{{unknown_variable}}")]
    [InlineData("{{contact-phone}}")]
    [InlineData("{{ field_name }}")]
    [InlineData("{{unfinished")]
    [InlineData("stray}}")]
    [InlineData("{{{nested}}}")]
    [InlineData("{{field_name}}}")]
    public void RenderRejectsEveryResidualOrMalformedPlaceholder(string placeholder)
    {
        Assert.Throws<InvalidOperationException>(() => CommercialTemplatePolicy.Render(
            ValidTemplate().SubjectTemplate,
            ValidTemplate().BodyTemplate + " " + placeholder,
            "Negócio fictício",
            ValidRenderRequest(),
            "https://preview.example/preview/approved-token"));
    }

    [Theory]
    [InlineData("Garantimos vendas para sua empresa")]
    [InlineData("Uma solução sem risco")]
    [InlineData("Resultados 100% garantido")]
    public void TemplateRejectsUnsupportedPromises(string claim)
    {
        var errors = CommercialTemplatePolicy.ValidateTemplate(
            ValidTemplate() with { BodyTemplate = ValidTemplate().BodyTemplate + " " + claim });

        Assert.Contains(errors, error => error.Contains("unsupported promises"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("rejected", false)]
    [InlineData("approved", true)]
    public void OnlyLatestApprovedReviewAllowsRendering(string? decision, bool expected)
    {
        Assert.Equal(expected, CommercialTemplatePolicy.CanRender(decision));
    }

    [Fact]
    public void PreviewUrlIsDetectedAsAnApprovedServerManagedDependency()
    {
        Assert.True(CommercialTemplatePolicy.RequiresApprovedPreview(
            "Veja a demonstração",
            "A demonstração revisada está em {{preview_url}}."));
        Assert.True(CommercialTemplatePolicy.IsServerManagedVariable("preview-url"));
        Assert.False(CommercialTemplatePolicy.RequiresApprovedPreview(
            "Retomando o contato",
            "Olá. Este acompanhamento não inclui uma prévia privada."));
    }

    [Fact]
    public void RequestCannotInjectPreviewUrl()
    {
        var request = ValidRenderRequest() with
        {
            Variables = new Dictionary<string, string>
            {
                ["preview_url"] = "https://attacker.example/preview"
            }
        };

        var errors = CommercialTemplatePolicy.ValidateRender("initial_email", request);

        Assert.Contains(errors, error => error.Contains("server-managed"));
        Assert.Throws<InvalidOperationException>(() => CommercialTemplatePolicy.Render(
            "Veja a demonstração",
            ValidTemplate().BodyTemplate + " {{preview_url}}",
            "Negócio fictício",
            request));
    }

    [Fact]
    public void ApprovedPreviewUrlCanOnlyBeInsertedByTheServerRenderPath()
    {
        var rendered = CommercialTemplatePolicy.Render(
            "Veja a demonstração",
            ValidTemplate().BodyTemplate + " Acesse {{preview_url}}.",
            "Negócio fictício",
            ValidRenderRequest(),
            "https://preview.example/preview/persisted-approved-token");

        Assert.Contains("persisted-approved-token", rendered.Body);
        Assert.DoesNotContain("{{preview_url}}", rendered.Body);
    }

    [Fact]
    public void RenderedPreviewContainsDisclosuresAndNoDeliverySideEffect()
    {
        var request = ValidRenderRequest();
        var rendered = CommercialTemplatePolicy.Render(
            ValidTemplate().SubjectTemplate,
            ValidTemplate().BodyTemplate,
            "Negócio fictício",
            request,
            "https://preview.example/preview/approved-token");

        Assert.Contains("Danilo", rendered.Body);
        Assert.Contains("VitrineFlow", rendered.Body);
        Assert.Contains("oportunidade", rendered.Body);
        Assert.Contains("REMOVER", rendered.Body);
        Assert.DoesNotContain("{{", rendered.Subject + rendered.Body);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("Se preferir, responda com seu WhatsApp para continuarmos por lá.", "WhatsApp")]
    public void OptionalWhatsAppInvitationIsAlwaysResolvedWithoutLeavingAPlaceholder(
        string? invitation,
        string expectedFragment)
    {
        var request = ValidRenderRequest() with { WhatsAppInvitation = invitation };

        var rendered = CommercialTemplatePolicy.Render(
            ValidTemplate().SubjectTemplate,
            ValidTemplate().BodyTemplate,
            "Negócio fictício",
            request,
            "https://preview.example/preview/approved-token");

        Assert.DoesNotContain("{{whatsapp_invitation}}", rendered.Body);
        if (!string.IsNullOrEmpty(expectedFragment))
        {
            Assert.Contains(expectedFragment, rendered.Body);
        }
    }

    [Theory]
    [InlineData("initial_email")]
    [InlineData("proposal")]
    public void InitialEmailAndProposalRequireApprovedPreviewAndOptionalWhatsappSlots(string templateType)
    {
        var template = ValidTemplate() with
        {
            TemplateType = templateType,
            BodyTemplate = ValidTemplate().BodyTemplate
                .Replace(" {{preview_url}}", string.Empty, StringComparison.Ordinal)
                .Replace(" {{whatsapp_invitation}}", string.Empty, StringComparison.Ordinal)
                + (templateType == "proposal" ? " {{proposal_summary}}" : string.Empty)
        };

        var errors = CommercialTemplatePolicy.ValidateTemplate(template);

        Assert.Contains(errors, error => error.Contains("{{preview_url}}"));
        Assert.Contains(errors, error => error.Contains("{{whatsapp_invitation}}"));
    }

    [Fact]
    public void PortugueseRemovalInstructionIsAcceptedAsAnExplicitOptOut()
    {
        var request = ValidRenderRequest() with
        {
            OptOutInstructions = "basta responder pedindo a remoção e não enviaremos novos contatos"
        };

        Assert.Empty(CommercialTemplatePolicy.ValidateRender("initial_email", request));
    }

    private static CreateCommercialTemplateRequest ValidTemplate() =>
        new(
            "initial_email",
            "Uma ideia para {{business_name}}",
            "Olá, {{business_name}}. Sou {{sender_name}}, da {{sender_company}}. "
            + "Escrevo porque {{contact_reason}}. Veja {{preview_url}}. "
            + "{{whatsapp_invitation}} Para encerrar, {{opt_out_instructions}}");

    private static RenderCommercialTemplateRequest ValidRenderRequest() =>
        new(
            "Danilo",
            "VitrineFlow",
            "identificamos uma oportunidade de melhorar sua presença digital",
            "responda REMOVER para não receber novos contatos");
}
