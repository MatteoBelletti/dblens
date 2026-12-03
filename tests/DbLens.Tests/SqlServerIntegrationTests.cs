using DbLens.Core.Models;
using DbLens.SqlServer;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for SqlServerInspector.GetSchemaOverviewAsync.
/// Requires the dblens-sqlserver container to be running (docker-compose up sqlserver).
/// Skipped automatically when SQL Server is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class SqlServerIntegrationTests(SqlServerFixture fixture) : SchemaOverviewTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    private readonly SqlServerFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;



    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_ExcludesSystemSchemas_ByDefault()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest());

        result.Schemas.Should().NotContain(s =>
            s.Name == "sys" || s.Name == "INFORMATION_SCHEMA" || s.Name.StartsWith("db_"));
    }


    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_IncludeSystemSchemas_DoesNotThrowAndReturnsTables()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // In SQL Server user databases, sys.objects does not expose system catalog views,
        // so IncludeSystemSchemas has no practical effect — but it must not throw.
        var result = await _fixture.Inspector!.GetSchemaOverviewAsync(
            new SchemaOverviewRequest(IncludeSystemSchemas: true));

        result.Schemas.Should().Contain(s => s.Name == "dbo");
        result.Schemas.SelectMany(s => s.Objects).Should().NotBeEmpty();
    }











    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_ViewsExcluded_WhenIncludeViewsFalse()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetSchemaOverviewAsync(
            new SchemaOverviewRequest(IncludeViews: false));

        result.Schemas.SelectMany(s => s.Objects)
            .Should().OnlyContain(o => o.Kind == DatabaseObjectKind.Table);
    }
}

/// <summary>xUnit fixture for SQL Server integration tests.</summary>
public sealed class SqlServerFixture : IAsyncLifetime, IDatabaseFixture
{
    public string DialectName => "SqlServer";

    private const string DefaultConnectionString =
        "Server=localhost,1434;Database=dblens_demo;User Id=dblens_reader;Password=ReaderPassword123!;TrustServerCertificate=true";

    // sa, for asserting that a write-capable login is refused.
    private static string ConnectionString =>
        Environment.GetEnvironmentVariable("DBLENS_TEST_SS_CONNECTION") ?? DefaultConnectionString;

    private static string AdminConnectionString => SqlServerAdmin.ConnectionString;

    public Task RunWorkloadAsync() => IndexWorkload.OnSqlServerAsync(ConnectionString, "users");

    public DbLens.Core.Abstractions.IDatabaseInspector CreateAdminInspector(bool readOnlyLoginOnLocalhost = false) =>
        new SqlServerInspector(AdminConnectionString, NullLogger<SqlServerInspector>.Instance)
        {
            ReadOnlyLoginOnLocalhost = readOnlyLoginOnLocalhost,
        };

    public bool IsReachable { get; private set; }
    public SqlServerInspector? Inspector { get; private set; }

    DbLens.Core.Abstractions.IDatabaseInspector? IDatabaseFixture.Inspector => Inspector;

    public string UserSchema => "dbo";

    public async Task InitializeAsync()
    {
        try
        {
            Inspector = new SqlServerInspector(ConnectionString, NullLogger<SqlServerInspector>.Instance);
            IsReachable = await Inspector.TestConnectionAsync(
                new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token);
        }
        catch
        {
            IsReachable = false;
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
