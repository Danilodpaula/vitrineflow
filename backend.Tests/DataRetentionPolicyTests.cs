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

    [Theory]
    [InlineData("refused", true)]
    [InlineData("removed", true)]
    [InlineData("interested", false)]
    [InlineData("opted_out", false)]
    public void TerminalCommercialProjectionIsOwnedByRefusalRetention(
        string status,
        bool expected)
    {
        Assert.Equal(expected, DataRetentionPolicy.IsCommercialClosureStatus(status));
    }

    [Fact]
    public void SuppressionHashIsDeterministicAndDoesNotExposeTheIdentity()
    {
        var key = new string('k', 32);
        var hash = DataRetentionPolicy.CreateSuppressionHash(
            key,
            "fictitious_dataset",
            null,
            " Empresa Fictícia ",
            " Climatização ",
            " Manaus ",
            " AM ");
        var equivalentHash = DataRetentionPolicy.CreateSuppressionHash(
            key,
            "fictitious_dataset",
            null,
            "empresa fictícia",
            "climatização",
            "manaus",
            "am");

        Assert.Equal(equivalentHash, hash);
        Assert.StartsWith("hmac-sha256:v1:", hash);
        Assert.Equal(79, hash.Length);
        Assert.DoesNotContain("empresa", hash);
        Assert.DoesNotContain("manaus", hash);
    }

    [Fact]
    public void OfficialExternalIdentitySurvivesMutableRegistryFields()
    {
        var key = new string('k', 32);
        var original = DataRetentionPolicy.CreateSuppressionHash(
            key,
            "cnpj_open_data",
            "12345678000195",
            "empresa antiga",
            "segmento antigo",
            "manaus",
            "am");
        var updated = DataRetentionPolicy.CreateSuppressionHash(
            key,
            "CNPJ_OPEN_DATA",
            "12345678000195",
            "empresa renomeada",
            "segmento atualizado",
            "presidente figueiredo",
            "am");

        Assert.Equal(original, updated);
    }

    [Fact]
    public void SuppressionHashesAreKeyedAndRejectPublicPlaceholders()
    {
        var first = DataRetentionPolicy.CreateSuppressionHash(
            new string('a', 32), "manual_validated", null, "empresa", "segmento", "manaus", "am");
        var second = DataRetentionPolicy.CreateSuppressionHash(
            new string('b', 32), "manual_validated", null, "empresa", "segmento", "manaus", "am");

        Assert.NotEqual(first, second);
        Assert.Throws<InvalidOperationException>(() => DataRetentionPolicy.CreateSuppressionHash(
            "replace-with-a-long-random-key", "manual_validated", null, "empresa", "segmento", "manaus", "am"));
    }

    [Fact]
    public void LegacySuppressionHashRemainsReadableDuringMigration()
    {
        var legacy = DataRetentionPolicy.CreateLegacySuppressionHash(
            " Empresa Fictícia ",
            " Climatização ",
            " Manaus ",
            " AM ");
        var equivalentLegacy = DataRetentionPolicy.CreateLegacySuppressionHash(
            "empresa fictícia",
            "climatização",
            "manaus",
            "am");
        var current = DataRetentionPolicy.CreateSuppressionHash(
            new string('k', 32),
            "fictitious_dataset",
            null,
            "empresa fictícia",
            "climatização",
            "manaus",
            "am");

        Assert.Equal(equivalentLegacy, legacy);
        Assert.StartsWith("sha256:", legacy);
        Assert.Equal(71, legacy.Length);
        Assert.NotEqual(current, legacy);
    }
}
