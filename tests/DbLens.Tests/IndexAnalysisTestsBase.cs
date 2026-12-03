using DbLens.Core.Analysis.Indexes;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>The index analysis on the demo, the same on both engines: what is the same is here, what the engines do differently is asserted in the derived class.</summary>
public abstract class IndexAnalysisTestsBase(IDatabaseFixture fixture)
{
    private bool ShouldSkip => !fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task AnalyzeIndexes_UserSchema_ReturnsAtLeastFourFindings()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeIndexesAsync(
            new AnalyzeIndexesRequest(Schema: fixture.UserSchema, IncludeUnusedIndexes: false));

        result.Findings.Should().HaveCountGreaterThanOrEqualTo(4,
            "the public demo schema has at least 7 FK-without-index issues");
        result.Summary.TotalFindings.Should().Be(result.Findings.Count);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task AnalyzeIndexes_UserSchema_FkWithoutIndex_DetectedOnExpectedTables()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeIndexesAsync(
            new AnalyzeIndexesRequest(Schema: fixture.UserSchema, IncludeUnusedIndexes: false));

        var fkFindings = result.Findings.Where(f => f.RuleId == "fk-without-index").ToList();

        // These tables have FK columns with no covering index in the demo schema
        var tablesWithIssue = fkFindings.Select(f => f.Table).ToHashSet();
        tablesWithIssue.Should().Contain($"{fixture.UserSchema}.addresses", "addresses.user_id has no index");
        tablesWithIssue.Should().Contain($"{fixture.UserSchema}.orders", "orders.user_id has no index");
        tablesWithIssue.Should().Contain($"{fixture.UserSchema}.categories", "categories.parent_id has no index");
        tablesWithIssue.Should().Contain($"{fixture.UserSchema}.products", "products.category_id has no index");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task AnalyzeIndexes_UnusedIndexMinDays_ExceedsUptimeDays_SkipsRuleAndAddsCaveat()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // int.MaxValue days far exceeds any real DB uptime (~5.9M years).
        var result = await fixture.Inspector!.AnalyzeIndexesAsync(
            new AnalyzeIndexesRequest(
                Schema: fixture.UserSchema,
                IncludeUnusedIndexes: true,
                UnusedIndexMinDays: int.MaxValue));

        result.Findings.Should().NotContain(f => f.RuleId == "unused-index",
            "unused-index rule should be skipped when uptime < unusedIndexMinDays");
        result.Caveats.Should().Contain(c => c.Contains("unused-index"),
            "a caveat must explain why the rule was skipped");
    }
}
