using DbLens.Core.Abstractions;
using DbLens.Core.Analysis.Cascade;
using DbLens.Core.Analysis.Denormalization;
using DbLens.Core.Analysis.EfCore;
using DbLens.Core.Analysis.Fragmentation;
using DbLens.Core.Analysis.Gdpr;
using DbLens.Core.Analysis.Glossary;
using DbLens.Core.Analysis.HotQueries;
using DbLens.Core.Analysis.Hygiene;
using DbLens.Core.Analysis.Indexes;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Analysis.QueryPlan;
using DbLens.Core.Analysis.Receipts;
using DbLens.Core.Analysis.Relationships;
using DbLens.Core.Models;
using DbLens.Mcp.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DbLens.Tests;

/// <summary>
/// An inspector for tool tests: every call is unsupported except the one a test overrides. A new
/// IDatabaseInspector method gets its throwing default here, once.
/// </summary>
internal class StubInspector : IDatabaseInspector
{
    public DatabaseDialect Dialect => DatabaseDialect.PostgreSql;
    public string DatabaseName => "stub";
    public Task<bool> TestConnectionAsync(CancellationToken ct = default) => Task.FromResult(true);
    public Target Describe(TargetSource source) => new(Dialect, "stub", null, DatabaseName, "stub", true, source);
    public Task<string> GetServerVersionAsync(CancellationToken ct = default) => Task.FromResult("stub 1.0");
    public virtual Task<DatabaseSchemaOverview> GetSchemaOverviewAsync(SchemaOverviewRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public virtual Task<TableDetailsResult> GetTableDetailsAsync(TableDetailsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AnalyzeIndexesResult> AnalyzeIndexesAsync(AnalyzeIndexesRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<ScanGdprResult> ScanGdprAsync(ScanGdprRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AnalyzeDenormalizationResult> AnalyzeDenormalizationAsync(AnalyzeDenormalizationRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AnalyzeFragmentationResult> AnalyzeFragmentationAsync(AnalyzeFragmentationRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<ExplainQueryResult> ExplainQueryAsync(ExplainQueryRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<CheckMigrationSafetyResult> CheckMigrationSafetyAsync(CheckMigrationSafetyRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<InferRelationshipsResult> InferRelationshipsAsync(InferRelationshipsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<QueryWithReceiptResult> QueryWithReceiptAsync(QueryWithReceiptRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<GlossaryResult> BuildGlossaryAsync(GlossaryRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<CheckCascadePathsResult> CheckCascadePathsAsync(CheckCascadePathsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<CompareEfModelResult> CompareEfModelAsync(CompareEfModelRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<FindHotQueriesResult> FindHotQueriesAsync(FindHotQueriesRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AnalyzeTableHygieneResult> AnalyzeTableHygieneAsync(AnalyzeTableHygieneRequest request, CancellationToken ct = default) => throw new NotSupportedException();
}

/// <summary>The services a tool asks for: the databases the server is configured for. Both dialects answer, as with the demo fallback on.</summary>
internal sealed class StubServices : IServiceProvider
{
    public object? GetService(Type serviceType) =>
        serviceType == typeof(ConfiguredDatabases)
            ? new ConfiguredDatabases(new ConfigurationBuilder()
                .AddInMemoryCollection([new("DbLens:DemoFallback", "true")]).Build())
            : null;
}

/// <summary>Builds the inspector of every call, from the connection string the call reached.</summary>
internal sealed class StubFactory(Func<IDatabaseInspector> inspector, Action<DatabaseDialect, string>? onCreate = null)
    : IDatabaseInspectorFactory
{
    public IDatabaseInspector Create(DatabaseDialect dialect, string connectionString)
    {
        onCreate?.Invoke(dialect, connectionString);
        return inspector();
    }
}
