using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Gdpr;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for SqlServerInspector.ScanGdprAsync.
/// Requires the dblens-sqlserver container running with the demo schema.
/// Skipped automatically when SQL Server is not reachable.
/// </summary>
public sealed class SqlServerGdprTests(SqlServerFixture fixture) : GdprTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    private readonly SqlServerFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task ScanGdpr_Result_AlwaysContainsDisclaimer()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.ScanGdprAsync(
            new ScanGdprRequest(Schema: "dbo"));

        result.Disclaimer.Should().NotBeNullOrWhiteSpace();
    }
}
