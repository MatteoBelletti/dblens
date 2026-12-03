using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Fragmentation;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for PostgresInspector.AnalyzeFragmentationAsync.
/// Requires the dblens-postgres container to be running (docker-compose up postgres) with the
/// pgstattuple extension created by db/postgres/01-schema.sql.
/// Skipped automatically when PostgreSQL is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class PostgresFragmentationTests(PostgresFixture fixture) : FragmentationTestsBase(fixture), IClassFixture<PostgresFixture>
{
    private readonly PostgresFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;


    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_PgStatTupleInstalled_StatsAreAvailable()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: "public"));

        result.StatsAvailable.Should().BeTrue(
            "db/postgres/01-schema.sql creates the pgstattuple extension");
    }





    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_SourceDescriptionMentionsBtreeLimitation()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(Schema: "public", MinPageCount: 0));

        result.Caveats.Should().Contain(c => c.Contains("btree"));
    }



    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_IncludePageDensity_PopulatesDensityWithoutError()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
            new AnalyzeFragmentationRequest(
                Schema: "public", MinPageCount: 0, IncludePageDensity: true));

        result.StatsAvailable.Should().BeTrue();
        result.Caveats.Should().NotContain(c => c.Contains("Page density was not collected"));
    }


    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_AnIndexThatFailsToBeMeasured_IsNamed_AndTheOthersAreMeasured()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // pgstatindex refuses an invalid index (what a failed CREATE INDEX CONCURRENTLY leaves behind).
        var table = $"frag_probe_{Guid.NewGuid():N}";
        await using var admin = new Npgsql.NpgsqlConnection(PostgresAdmin.ConnectionString);
        await admin.OpenAsync();
        await Run(admin, $"CREATE TABLE public.{table}(id int, v int); CREATE INDEX {table}_ok ON public.{table}(id); CREATE INDEX {table}_bad ON public.{table}(v);");
        await Run(admin, $"UPDATE pg_index SET indisvalid = false WHERE indexrelid = 'public.{table}_bad'::regclass");

        try
        {
            var result = await _fixture.Inspector!.AnalyzeFragmentationAsync(
                new AnalyzeFragmentationRequest(Schema: "public", Tables: [table], MinPageCount: 0));

            result.StatsAvailable.Should().BeTrue();
            result.Summary.IndexesAnalyzed.Should().Be(1, "the valid index is measured");
            result.Summary.IndexesNotMeasured.Should().Be(1);
            result.Caveats.Should().Contain(c => c.Contains($"'{table}_bad' on 'public.{table}'") && c.Contains("is not valid"));
        }
        finally
        {
            await Run(admin, $"DROP TABLE public.{table}");
        }

        static async Task Run(Npgsql.NpgsqlConnection connection, string sql)
        {
            await using var command = new Npgsql.NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
