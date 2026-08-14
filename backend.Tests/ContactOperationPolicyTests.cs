using Xunit;

public sealed class ContactOperationPolicyTests
{
    [Fact]
    public void ValidContactRecordHasNoErrors()
    {
        var request = new RecordContactRequest(
            "outreach",
            "email",
            "sent",
            "Mensagem comercial fictícia registrada.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Empty(errors);
    }

    [Fact]
    public void OutboundWhatsAppRequestFlagIsNotTreatedAsConsentEvidence()
    {
        var request = new RecordContactRequest(
            "follow_up",
            "whatsapp",
            "sent",
            "Acompanhamento fictício sem opt-in.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Empty(errors);
        Assert.True(CommercialConsentPolicy.RequiresPersistedConsent("whatsapp", "follow_up"));
    }

    [Fact]
    public void InboundWhatsAppDoesNotRequireOptInFlag()
    {
        var request = new RecordContactRequest(
            "inbound",
            "whatsapp",
            "responded",
            "O negócio iniciou a conversa.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("opted_out")]
    [InlineData("do_not_contact")]
    public void RefusalStatusesCannotBypassOperationalBlock(string status)
    {
        var request = new RecordContactRequest(
            "note",
            "other",
            status,
            "Pedido de bloqueio fictício.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Contains(errors, error => error.StartsWith("status must be one of"));
    }

    [Fact]
    public void FutureContactIsRejected()
    {
        var now = new DateTime(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);
        var request = new RecordContactRequest(
            "outreach",
            "email",
            "sent",
            "Contato fictício no futuro.",
            OccurredAt: now.AddMinutes(6));

        var errors = ContactOperationPolicy.ValidateContact(request, now);

        Assert.Contains("occurredAt cannot be in the future.", errors);
    }

    [Theory]
    [InlineData("outreach")]
    [InlineData("inbound")]
    [InlineData("meeting")]
    [InlineData("note")]
    public void FollowUpSentStatusRequiresFollowUpContactType(string contactType)
    {
        var request = new RecordContactRequest(
            contactType,
            "email",
            "follow_up_sent",
            "Resultado de acompanhamento inconsistente.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Contains("status follow_up_sent requires contactType follow_up.", errors);
    }

    [Fact]
    public void FollowUpSentStatusIsAcceptedForFollowUpContactType()
    {
        var request = new RecordContactRequest(
            "follow_up",
            "email",
            "follow_up_sent",
            "Acompanhamento comercial registrado.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Empty(errors);
    }

    [Fact]
    public void ExplicitConsentCategoryCannotOverrideServerDerivation()
    {
        var request = new RecordContactRequest(
            "outreach",
            "whatsapp",
            "sent",
            "Contato com categoria adulterada.",
            ConsentCategory: "follow_up");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Contains(errors, error => error.StartsWith("consentCategory must match"));
    }

    [Theory]
    [InlineData(6, 0, false)]
    [InlineData(7, 0, true)]
    [InlineData(10, 0, true)]
    [InlineData(11, 0, false)]
    [InlineData(8, 1, false)]
    public void FollowUpIsLimitedToOneEntryBetweenSevenAndTenDays(
        int daysAfterInitial,
        int existingFollowUps,
        bool expectedValid)
    {
        var initial = new DateTime(2026, 8, 1, 12, 0, 0, DateTimeKind.Utc);

        var errors = ContactOperationPolicy.ValidateFollowUpSchedule(
            initial,
            existingFollowUps,
            initial.AddDays(daysAfterInitial));

        Assert.Equal(expectedValid, errors.Count == 0);
    }

    [Fact]
    public void FollowUpRequiresAnInitialOutreach()
    {
        var errors = ContactOperationPolicy.ValidateFollowUpSchedule(
            initialContactAt: null,
            existingFollowUps: 0,
            DateTime.UtcNow);

        Assert.Contains(errors, error => error.Contains("initial outreach"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não")]
    public void BlockReasonMustBeExplicit(string reason)
    {
        var errors = ContactOperationPolicy.ValidateBlock(new BlockBusinessRequest(reason));

        Assert.NotEmpty(errors);
    }
}
