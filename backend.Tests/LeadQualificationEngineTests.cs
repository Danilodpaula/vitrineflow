using Xunit;
using Microsoft.Extensions.Configuration;

public sealed class LeadQualificationEngineTests
{
    [Fact]
    public void CapacityAt22_DoesNotTriggerCapacityBlock()
    {
        var input = BaseInput() with
        {
            IsActive = true,
            YearsInOperation = 1,
            HasVisibleCommercialStructure = true,
            HasOrganizedCommercialChannels = true,
            HasRecentPublicActivity = true,
            HasOwnWebsite = false,
            HasFragmentedOrInconsistentInformation = true,
            HasPublicCommercialContact = true,
            ProblemHasDemonstrableEvidence = true
        };

        var result = LeadQualificationEngine.Evaluate(input);

        Assert.Equal(22, result.InvestmentCapacity.Score);
        Assert.DoesNotContain(result.Decision.Reasons, reason => reason.StartsWith("Capacidade provável"));
    }

    [Fact]
    public void NeedAt22_DoesNotTriggerNeedBlock()
    {
        var input = BaseInput() with
        {
            IsActive = true,
            YearsInOperation = 3,
            OffersHighValueOrRecurringServices = true,
            HasOrganizedCommercialChannels = true,
            HasRecentPublicActivity = true,
            HasOwnWebsite = false,
            HasVisibleContactOrQuote = false,
            HasFragmentedOrInconsistentInformation = true,
            HasPublicCommercialContact = true,
            ProblemHasDemonstrableEvidence = true,
            DecisionLikelyConcentrated = true
        };

        var result = LeadQualificationEngine.Evaluate(input);

        Assert.Equal(22, result.DigitalNeed.Score);
        Assert.DoesNotContain(result.Decision.Reasons, reason => reason.Contains("Necessidade digital abaixo"));
    }

    [Fact]
    public void ScoreAt60_RequiresManualReview()
    {
        var input = BaseInput() with
        {
            IsActive = true,
            YearsInOperation = 3,
            HasVisibleCommercialStructure = true,
            OffersHighValueOrRecurringServices = true,
            HasOwnWebsite = false,
            HasVisibleContactOrQuote = false,
            HasFragmentedOrInconsistentInformation = true,
            HasUsefulContentWithAuthorizationPotential = true,
            HasPublicCommercialContact = true,
            ProblemHasDemonstrableEvidence = true
        };

        var result = LeadQualificationEngine.Evaluate(input);

        Assert.Equal(60, result.FinalScore);
        Assert.Equal("manual_review", result.Decision.Priority);
        Assert.False(result.Decision.CanEnterPreviewQueue);
    }

    [Fact]
    public void ScoreAt75_RequiresBothHumanConfirmationsBeforePreview()
    {
        var input = BaseInput() with
        {
            IsActive = true,
            YearsInOperation = 3,
            HasVisibleCommercialStructure = true,
            OffersHighValueOrRecurringServices = true,
            HasOrganizedCommercialChannels = true,
            HasRecentPublicActivity = true,
            HasOwnWebsite = true,
            WebsiteWorksWellOnMobile = false,
            WebsiteIsSlowOrHardToNavigate = true,
            HasBrokenLinks = true,
            HasVisibleContactOrQuote = false,
            HasFragmentedOrInconsistentInformation = true,
            HasUsefulContentWithAuthorizationPotential = true,
            HasPublicCommercialContact = true,
            ProblemHasDemonstrableEvidence = true,
            ScopeFitsControlledPackage = true
        };

        var pending = LeadQualificationEngine.Evaluate(input);
        var approved = LeadQualificationEngine.Evaluate(input with
        {
            HumanReviewedQualification = true,
            HumanConfirmedCommercialChannel = true
        });

        Assert.Equal(75, pending.FinalScore);
        Assert.Equal("human_review_before_preview", pending.Decision.Action);
        Assert.False(pending.Decision.CanEnterPreviewQueue);
        Assert.Equal("enter_preview_queue", approved.Decision.Action);
        Assert.True(approved.Decision.CanEnterPreviewQueue);
    }

    [Fact]
    public void MissingWebsite_DoesNotScoreTechnicalWebsiteDefects()
    {
        var result = LeadQualificationEngine.Evaluate(BaseInput() with
        {
            HasOwnWebsite = false,
            WebsiteIsSlowOrHardToNavigate = true,
            HasBrokenLinks = true
        });

        var technicalCriterion = result.DigitalNeed.Criteria.Single(
            criterion => criterion.Criterion == "Lentidão, navegação difícil ou links quebrados");
        Assert.Equal(0, technicalCriterion.Points);
    }

    [Fact]
    public void ReportedCapitalSocial_IsKeptAsAnIgnoredSignal()
    {
        var result = LeadQualificationEngine.Evaluate(BaseInput() with
        {
            ReportedCapitalSocial = "informado em cadastro público"
        });

        var ignored = Assert.Single(result.IgnoredSignals);
        Assert.Equal("Capital social", ignored.Label);
        Assert.Equal("ignored_signal", ignored.Source);
    }

    [Fact]
    public void PersistedWebsiteSignalsOverridePresenceAndMobileClaims()
    {
        var input = BaseInput() with
        {
            HasOwnWebsite = false,
            WebsiteWorksWellOnMobile = false
        };
        var signals = new WebsiteQualificationSignals(
            "verified",
            "ready",
            "good",
            new[]
            {
                new WebsiteQualityCheck(
                    "response_time",
                    "Tempo de resposta",
                    "passed",
                    10,
                    10,
                    "Resposta rápida.")
            });

        var result = WebsiteQualificationSignalPolicy.Apply(input, signals);

        Assert.True(result.HasOwnWebsite);
        Assert.True(result.WebsiteWorksWellOnMobile);
        Assert.False(result.ProblemHasDemonstrableEvidence);
    }

    [Fact]
    public void PersistedWebsiteIssuesBecomeDemonstrableQualificationEvidence()
    {
        var signals = new WebsiteQualificationSignals(
            "verified",
            "needs_attention",
            "critical",
            new[]
            {
                new WebsiteQualityCheck(
                    "response_time",
                    "Tempo de resposta",
                    "failed",
                    0,
                    10,
                    "Resposta lenta.")
            });

        var result = WebsiteQualificationSignalPolicy.Apply(BaseInput(), signals);

        Assert.False(result.WebsiteWorksWellOnMobile);
        Assert.True(result.WebsiteIsSlowOrHardToNavigate);
        Assert.True(result.ProblemHasDemonstrableEvidence);
    }

    [Fact]
    public void MissingVerifiedWebsiteSignalsPreservesSubmittedQualification()
    {
        var input = BaseInput() with
        {
            HasOwnWebsite = false,
            WebsiteWorksWellOnMobile = false
        };

        var result = WebsiteQualificationSignalPolicy.Apply(
            input,
            new WebsiteQualificationSignals(
                "unavailable",
                "not_checked",
                "not_checked",
                Array.Empty<WebsiteQualityCheck>()));

        Assert.Equal(input, result);
    }

    [Theory]
    [InlineData("approved", "enter_preview_queue", true, false)]
    [InlineData("rejected", "archive", false, false)]
    [InlineData("deferred", "manual_review_before_investment", false, true)]
    public void PersistedReviewControlsPreviewQueue(
        string reviewDecision,
        string expectedAction,
        bool expectedInQueue,
        bool expectedHumanReview)
    {
        var eligibleResult = LeadQualificationSamples.GetQualifiedLeads()[0];
        var review = new QualificationReview(
            reviewDecision,
            "Decisão registrada no teste.",
            "danilo",
            DateTime.UtcNow);

        var reviewed = QualificationRepository.ApplyReview(eligibleResult, review);

        Assert.Equal(expectedAction, reviewed.Decision.Action);
        Assert.Equal(expectedInQueue, reviewed.Decision.CanEnterPreviewQueue);
        Assert.Equal(expectedHumanReview, reviewed.Decision.RequiresHumanReview);
        Assert.Equal(review, reviewed.Review);
        if (reviewDecision == "approved")
        {
            Assert.All(
                reviewed.ManualConfirmations,
                evidence => Assert.Contains("danilo", evidence.Details));
        }
    }

    [Fact]
    public void PreviewSummaryUsesConfiguredBaseUrlAndMarksExpiredPreview()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Preview:PublicBaseUrl"] = "http://preview.example:4173/"
            })
            .Build();
        var token = new string('a', 32);

        var summary = PreviewRepository.BuildSummary(
            configuration,
            Guid.NewGuid(),
            token,
            "climatizacao-v1",
            "active",
            DateTime.UtcNow.AddDays(-2),
            DateTime.UtcNow.AddDays(-1));

        Assert.Equal("expired", summary.Status);
        Assert.Equal($"http://preview.example:4173/preview/{token}", summary.Url);
    }

    private static LeadQualificationInput BaseInput() => new(
        "test-lead",
        "Empresa fictícia",
        "Climatização e refrigeração",
        IsActive: false,
        YearsInOperation: 0,
        HasVisibleCommercialStructure: false,
        OffersHighValueOrRecurringServices: false,
        HasPreviousBrandOrDigitalInvestment: false,
        HasOrganizedCommercialChannels: false,
        HasRecentPublicActivity: false,
        HasOwnWebsite: true,
        WebsiteWorksWellOnMobile: true,
        WebsiteIsSlowOrHardToNavigate: false,
        HasBrokenLinks: false,
        HasVisibleContactOrQuote: true,
        HasFragmentedOrInconsistentInformation: false,
        HasUsefulContentWithAuthorizationPotential: false,
        HasPublicCommercialContact: false,
        ProblemHasDemonstrableEvidence: false,
        DecisionLikelyConcentrated: false,
        ScopeFitsControlledPackage: false,
        HumanReviewedQualification: false,
        HumanConfirmedCommercialChannel: false);
}
