using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Cascade;
using DbLens.SqlServer;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for SqlServerInspector.CheckCascadePathsAsync.
/// Requires the dblens-sqlserver container to be running (docker-compose up sqlserver).
/// Skipped automatically when SQL Server is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class SqlServerCascadeTests(SqlServerFixture fixture) : CascadeTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    private readonly SqlServerFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;





    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task CheckCascadePaths_SelfReference_IsNoActionOnSqlServer()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // SQL Server forbids a self-referencing ON DELETE CASCADE (Msg 1785), so the demo hierarchy
        // is NO ACTION here. It must be reported as a blocking constraint, never as a cascade.
        var result = await _fixture.Inspector!.CheckCascadePathsAsync(
            new CheckCascadePathsRequest("dbo.categories"));

        result.Findings.Should().NotContain(f => f.RuleId == CascadeRuleIds.SelfReferencing);
        result.Findings.Should().Contain(f =>
            f.RuleId == CascadeRuleIds.BreaksWithRestrict && f.Table.EndsWith(".categories"));
    }








}
