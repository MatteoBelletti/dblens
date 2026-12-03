using DbLens.Core.Abstractions;
using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Fragmentation;
using DbLens.Postgres;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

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

/// <summary>pgstattuple in a schema of its own, outside the search_path of every login: it is found by its schema, not by its bare name.</summary>
public sealed class PostgresExtensionSchemaTests(PostgresExtensionSchemaFixture fixture) : IClassFixture<PostgresExtensionSchemaFixture>
{
    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_MeasuresWithTheExtensionInAnotherSchema()
    {
        Skip.If(!fixture.IsReachable, TestSkip.Reason);

        var result = await fixture.Inspector!.AnalyzeFragmentationAsync(new AnalyzeFragmentationRequest(Schema: "public", MinPageCount: 0));

        result.StatsAvailable.Should().BeTrue();
        result.Summary.IndexesAnalyzed.Should().BeGreaterThan(0);
        result.Summary.IndexesNotMeasured.Should().Be(0);
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AnalyzeFragmentation_ALoginThatMayRunTheFunctionButNotEnterItsSchema_IsToldSo_NotGivenAnEmptyAnalysis()
    {
        Skip.If(!fixture.IsReachable, TestSkip.Reason);

        // pg_monitor may execute pgstatindex, but the schema of the extension is closed to this login: nothing could be measured.
        var result = await fixture.LimitedInspector!.AnalyzeFragmentationAsync(new AnalyzeFragmentationRequest(Schema: "public", MinPageCount: 0));

        result.StatsAvailable.Should().BeFalse();
        result.Caveats.Should().Contain(c => c.Contains("may not run pgstatindex"));
    }
}

public sealed class PostgresExtensionSchemaFixture : IAsyncLifetime
{
    private const string Database = "dblens_ext";

    private const string SetupSql = """
        CREATE SCHEMA tuples;
        CREATE EXTENSION pgstattuple SCHEMA tuples;
        CREATE TABLE public.things (id int PRIMARY KEY, name text);
        INSERT INTO public.things SELECT g, 'n' || g FROM generate_series(1, 100) g;
        """;

    public bool IsReachable { get; private set; }

    public IDatabaseInspector? Inspector { get; private set; }

    public IDatabaseInspector? LimitedInspector { get; private set; }

    private bool _started;

    public async Task InitializeAsync()
    {
        if (!await PostgresAdmin.IsReachableAsync()) return;

        // From here a failure is a broken fixture, not an unreachable database: it must fail, not skip, and it is cleaned up.
        _started = true;
        await DropAsync();
        await PostgresAdmin.RecreateAsync(Database);
        await PostgresAdmin.ExecuteAsync(PostgresAdmin.On(Database), SetupSql);
        await PostgresAdmin.ExecuteAsync(PostgresAdmin.ConnectionString, "CREATE ROLE dblens_ext_limited LOGIN PASSWORD 'limited'; GRANT pg_monitor TO dblens_ext_limited");

        var reader = new Npgsql.NpgsqlConnectionStringBuilder(TestConnections.PostgreSql) { Database = Database };
        Inspector = new PostgresInspector(reader.ToString(), NullLogger<PostgresInspector>.Instance);
        LimitedInspector = new PostgresInspector(
            new Npgsql.NpgsqlConnectionStringBuilder(reader.ToString()) { Username = "dblens_ext_limited", Password = "limited" }.ToString(), NullLogger<PostgresInspector>.Instance);
        IsReachable = true;
    }

    public async Task DisposeAsync()
    {
        if (_started) await DropAsync();
    }

    // DROP DATABASE cannot share a statement batch with anything else.
    private static async Task DropAsync()
    {
        await PostgresAdmin.DropAsync(Database);
        await PostgresAdmin.ExecuteAsync(PostgresAdmin.ConnectionString, "DROP ROLE IF EXISTS dblens_ext_limited");
    }
}
