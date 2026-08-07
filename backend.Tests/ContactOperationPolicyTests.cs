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
    public void OutboundWhatsAppRequiresOptIn()
    {
        var request = new RecordContactRequest(
            "follow_up",
            "whatsapp",
            "sent",
            "Acompanhamento fictício sem opt-in.");

        var errors = ContactOperationPolicy.ValidateContact(request, DateTime.UtcNow);

        Assert.Contains(errors, error => error.Contains("whatsAppOptIn"));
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
    [InlineData("")]
    [InlineData("não")]
    public void BlockReasonMustBeExplicit(string reason)
    {
        var errors = ContactOperationPolicy.ValidateBlock(new BlockBusinessRequest(reason));

        Assert.NotEmpty(errors);
    }
}
