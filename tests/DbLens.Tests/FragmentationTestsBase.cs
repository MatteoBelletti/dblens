using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Fragmentation;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>The fragmentation analysis on the demo, the same on both engines: what is the same is here, what the engines do differently is asserted in the derived class.</summary>
public abstract class FragmentationTestsBase(IDatabaseFixture fixture)
{
    private bool ShouldSkip => !fixture.IsReachable;

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_DemoDatabaseIndexesAreTooSmallToReport()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: fixture.UserSchema));

        // The demo database holds only seed data, so every index sits well below the
        // default 1000-page floor and is deliberately skipped as not actionable.
        result.Findings.Should().BeEmpty();
        result.Summary.IndexesSkippedTooSmall.Should().BeGreaterThan(0);
        result.Caveats.Should().Contain(c => c.Contains("skipped"));
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_SummaryContainsAllRuleKeys()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: fixture.UserSchema));

        foreach (var rule in FragmentationRuleIds.All)
            result.Summary.ByRule.Should().ContainKey(rule);

        foreach (var severity in Enum.GetValues<Severity>())
            result.Summary.BySeverity.Should().ContainKey(severity.ToString());
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_UnknownSchema_ReturnsEmptyResult()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: "no_such_schema"));

        result.Findings.Should().BeEmpty();
        result.Summary.TotalFindings.Should().Be(0);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_DisclaimerIsAlwaysPresent()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: fixture.UserSchema));

        result.Disclaimer.Should().NotBeNullOrWhiteSpace();
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_WhenTheTimeBudgetIsSpent_EveryIndexLeftIsNamed()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: fixture.UserSchema, MinPageCount: 0, TotalBudgetSeconds: 0));

        result.Summary.IndexesAnalyzed.Should().Be(0);
        result.Summary.IndexesNotMeasured.Should().BeGreaterThan(0);
        result.Caveats.Should().Contain(c => c.Contains("over the time budget"));
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_MinPageCountZero_ReadsIndexesFromCatalog()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: fixture.UserSchema, MinPageCount: 0));

        result.StatsAvailable.Should().BeTrue();
        result.Summary.IndexesAnalyzed.Should().BeGreaterThan(0,
            "the public schema contains btree indexes");
        result.Summary.IndexesSkippedTooSmall.Should().Be(0);
    }
}
