using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Fragmentation;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for SqlServerInspector.AnalyzeFragmentationAsync.
/// Requires the dblens-sqlserver container to be running (docker-compose up sqlserver).
/// The sa login used by the demo has VIEW DATABASE STATE implicitly.
/// Skipped automatically when SQL Server is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class SqlServerFragmentationTests(SqlServerFixture fixture) : FragmentationTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    private readonly SqlServerFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;


    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_SaLogin_StatsAreAvailable()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: "dbo"));

        result.StatsAvailable.Should().BeTrue(
            "the demo sa login can read sys.dm_db_index_physical_stats");
    }





    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_LimitedModeIsReportedInCaveats()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: "dbo", MinPageCount: 0));

        result.Caveats.Should().Contain(c => c.Contains("LIMITED"));
    }


    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_IncludePageDensity_SwitchesToSampledMode()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(
                Schema: "dbo", MinPageCount: 0, IncludePageDensity: true));

        result.StatsAvailable.Should().BeTrue();
        result.Caveats.Should().Contain(c => c.Contains("SAMPLED"));
    }


}
