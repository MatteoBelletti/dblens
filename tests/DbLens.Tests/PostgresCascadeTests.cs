using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Cascade;
using DbLens.Postgres;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for PostgresInspector.CheckCascadePathsAsync.
/// Requires the dblens-postgres container to be running (docker-compose up postgres).
/// Skipped automatically when PostgreSQL is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class PostgresCascadeTests(PostgresFixture fixture) : CascadeTestsBase(fixture), IClassFixture<PostgresFixture>
{
    private readonly PostgresFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;





    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task CheckCascadePaths_SelfReferencing_ProducesSelfReferencingFinding()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // categories.parent_id → categories(id) ON DELETE CASCADE
        var result = await _fixture.Inspector!.CheckCascadePathsAsync(
            new CheckCascadePathsRequest("public.categories"));

        result.Findings.Should().Contain(f =>
            f.RuleId == CascadeRuleIds.SelfReferencing &&
            f.Table.EndsWith(".categories"));
    }








}
