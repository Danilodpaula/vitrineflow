using Xunit;

public sealed class HumanDecisionPolicyTests
{
    [Theory]
    [InlineData("contact")]
    [InlineData("proposal")]
    [InlineData("publication")]
    [InlineData("billing")]
    public void EveryCriticalActionAcceptsPersistedDecision(string actionType)
    {
        var errors = HumanDecisionPolicy.Validate(
            actionType,
            new RecordHumanDecisionRequest("approved", "Decisão humana documentada."));

        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("deferred")]
    public void EveryReviewDecisionIsAccepted(string decision)
    {
        var errors = HumanDecisionPolicy.Validate(
            "proposal",
            new RecordHumanDecisionRequest(decision, "Motivo comercial documentado."));

        Assert.Empty(errors);
    }

    [Fact]
    public void UnknownActionIsRejected()
    {
        var errors = HumanDecisionPolicy.Validate(
            "automatic_charge",
            new RecordHumanDecisionRequest("approved", "Não deve ser aceito."));

        Assert.Contains(errors, error => error.StartsWith("actionType must be one of"));
    }

    [Fact]
    public void ShortReasonIsRejected()
    {
        var errors = HumanDecisionPolicy.Validate(
            "billing",
            new RecordHumanDecisionRequest("approved", "sim"));

        Assert.Contains("reason must contain between 5 and 500 characters.", errors);
    }

    [Theory]
    [InlineData("outreach", true)]
    [InlineData("follow_up", true)]
    [InlineData("meeting", true)]
    [InlineData("inbound", false)]
    [InlineData("note", false)]
    public void OnlyOutboundContactTypesRequireApproval(string contactType, bool expected)
    {
        Assert.Equal(expected, HumanDecisionPolicy.RequiresApprovalForContactType(contactType));
    }

    [Fact]
    public void LatestApprovedDecisionAuthorizesLaterAction()
    {
        var approvedAt = new DateTime(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);
        var decision = Decision("approved", approvedAt);

        Assert.True(HumanDecisionPolicy.IsAuthorized(decision, approvedAt.AddMinutes(1)));
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("deferred")]
    public void NonApprovedDecisionDoesNotAuthorizeAction(string decision)
    {
        var decidedAt = new DateTime(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);

        Assert.False(HumanDecisionPolicy.IsAuthorized(Decision(decision, decidedAt), decidedAt.AddMinutes(1)));
    }

    [Fact]
    public void ApprovalRecordedAfterHistoricalActionDoesNotAuthorizeIt()
    {
        var actionAt = new DateTime(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);

        Assert.False(HumanDecisionPolicy.IsAuthorized(Decision("approved", actionAt.AddMinutes(1)), actionAt));
    }

    [Theory]
    [InlineData("refused", false)]
    [InlineData("removed", false)]
    [InlineData("approved", true)]
    [InlineData("contacted", true)]
    [InlineData(null, true)]
    public void TerminalCommercialStatusBlocksDecisionRecordingAndGate(
        string? commercialStatus,
        bool expected)
    {
        Assert.Equal(
            expected,
            HumanDecisionPolicy.CanRecordOrAuthorizeForCommercialStatus(commercialStatus));
    }

    private static HumanDecisionSnapshot Decision(string decision, DateTime decidedAt) =>
        new(Guid.NewGuid(), "contact", decision, "Motivo documentado.", "danilo", decidedAt);
}
