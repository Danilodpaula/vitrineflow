using Xunit;
using Microsoft.Extensions.Configuration;

public sealed class DataRetentionPolicyTests
{
    [Fact]
    public void DefaultSettingsMatchDocumentedRetentionWindows()
    {
        var configuration = new ConfigurationBuilder().Build();

        var settings = DataRetentionPolicy.FromConfiguration(configuration);

        Assert.True(settings.Enabled);
        Assert.Equal(TimeSpan.FromHours(24), settings.ScanInterval);
        Assert.Equal(500, settings.BatchSize);
        Assert.Equal(30, settings.ImportedUnanalyzedDays);
        Assert.Equal(90, settings.QualifiedUncontactedDays);
        Assert.Equal(90, settings.ContactedNoResponseDays);
        Assert.Equal(180, settings.InterestedOpportunityDays);
        Assert.Equal(30, settings.RefusedDetailsDays);
        Assert.Equal(30, settings.BackupDeletionPropagationDays);
    }

    [Fact]
    public void SettingsAreClampedToOperationalLimits()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Retention:ScanIntervalHours"] = "0",
                ["Retention:BatchSize"] = "99999",
                ["Retention:ImportedUnanalyzedDays"] = "0",
                ["Retention:InterestedOpportunityDays"] = "99999",
                ["Retention:BackupDeletionPropagationDays"] = "999"
            })
            .Build();

        var settings = DataRetentionPolicy.FromConfiguration(configuration);

        Assert.Equal(TimeSpan.FromHours(1), settings.ScanInterval);
        Assert.Equal(5_000, settings.BatchSize);
        Assert.Equal(1, settings.ImportedUnanalyzedDays);
        Assert.Equal(1_095, settings.InterestedOpportunityDays);
        Assert.Equal(90, settings.BackupDeletionPropagationDays);
    }

    [Fact]
    public void CutoffsUseUtcAndEachConfiguredWindow()
    {
        var settings = new DataRetentionSettings(
            true,
            TimeSpan.FromHours(12),
            100,
            30,
            90,
            91,
            180,
            31,
            30);
        var evaluatedAt = new DateTime(2026, 8, 7, 12, 0, 0, DateTimeKind.Utc);

        var cutoffs = DataRetentionPolicy.CalculateCutoffs(settings, evaluatedAt);

        Assert.Equal(evaluatedAt, cutoffs.EvaluatedAt);
        Assert.Equal(evaluatedAt.AddDays(-30), cutoffs.ImportedUnanalyzedBefore);
        Assert.Equal(evaluatedAt.AddDays(-90), cutoffs.QualifiedUncontactedBefore);
        Assert.Equal(evaluatedAt.AddDays(-91), cutoffs.ContactedNoResponseBefore);
        Assert.Equal(evaluatedAt.AddDays(-180), cutoffs.InterestedOpportunityBefore);
        Assert.Equal(evaluatedAt.AddDays(-31), cutoffs.RefusedDetailsBefore);
    }

    [Theory]
    [InlineData("attempted")]
    [InlineData("sent")]
    [InlineData("delivered")]
    [InlineData("follow_up_sent")]
    [InlineData("no_response")]
    public void ContactedNoResponseStatusesAreExplicit(string status)
    {
        Assert.Contains(status, DataRetentionPolicy.ContactedNoResponseStatuses);
    }

    [Theory]
    [InlineData("interested")]
    [InlineData("opportunity")]
    [InlineData("opportunity_interested")]
    public void InterestedStatusesAreExplicit(string status)
    {
        Assert.Contains(status, DataRetentionPolicy.InterestedStatuses);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("opted_out")]
    [InlineData("do_not_contact")]
    public void RefusalStatusesAreExplicit(string status)
    {
        Assert.Contains(status, DataRetentionPolicy.RefusalStatuses);
    }

    [Fact]
    public void SuppressionHashIsDeterministicAndDoesNotExposeTheIdentity()
    {
        var hash = DataRetentionPolicy.CreateSuppressionHash(
            " Empresa Fictícia ",
            " Climatização ",
            " Manaus ",
            " AM ");
        var equivalentHash = DataRetentionPolicy.CreateSuppressionHash(
            "empresa fictícia",
            "climatização",
            "manaus",
            "am");

        Assert.Equal(equivalentHash, hash);
        Assert.StartsWith("sha256:", hash);
        Assert.Equal(71, hash.Length);
        Assert.DoesNotContain("empresa", hash);
        Assert.DoesNotContain("manaus", hash);
    }
}
