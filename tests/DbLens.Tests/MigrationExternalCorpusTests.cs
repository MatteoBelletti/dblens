using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using FluentAssertions;
using Xunit;

namespace DbLens.Tests;

/// <summary>
/// check_migration_safety on the migrations of public projects (eShop, eShopOnWeb), as `dotnet ef migrations script`
/// writes them (scripts/generate-external-corpus.sh; sources, commits and licences in Fixtures/ExternalCorpus/README.md).
/// Nothing here was written for dblens: a statement the classifier does not recognize, or a severity that reads wrong,
/// is a finding about dblens.
/// </summary>
public sealed class MigrationExternalCorpusTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixtures", "ExternalCorpus");

    private static DatabaseDialect DialectOf(string project) =>
        project == "eShop" ? DatabaseDialect.PostgreSql : DatabaseDialect.SqlServer;

    private static string DefaultSchema(DatabaseDialect dialect) => dialect == DatabaseDialect.PostgreSql ? "public" : "dbo";

    private static string[] Migrations(string project, string context) =>
        [.. Directory.EnumerateFiles(Path.Combine(Folder, project, context), "*.sql").OrderBy(f => f, StringComparer.Ordinal)];

    public static TheoryData<string, string> Contexts()
    {
        var data = new TheoryData<string, string>();
        foreach (var directory in Directory.EnumerateDirectories(Folder, "*", SearchOption.AllDirectories).OrderBy(d => d, StringComparer.Ordinal))
        {
            var parts = Path.GetRelativePath(Folder, directory).Replace('\\', '/').Split('/');
            if (parts.Length == 2) data.Add(parts[0], parts[1]);
        }
        return data;
    }

    private const string Header =
        "# TO REVIEW by a person: the severities below were read from the engine (tables of 5 million rows, 1 GB), not decided.\n" +
        "# Read them as a DBA would before treating them as the expected answer. Points to look at first:\n" +
        "#  - CREATE INDEX on a table the same script creates is Medium, not High: the table is not in the catalog, so it has no size.\n" +
        "#  - A backfill without WHERE on a large table is High; with WHERE, Medium.\n" +
        "#  - SET NOT NULL is High on a large table: it reads every row under a lock that blocks writes.\n";

    // What stays Unknown on purpose: cheap, and not a table operation, so no rule applies. Each entry is the start of the
    // statement and the reason; the caveat "not recognized" is then the right thing to tell a reader.
    private static readonly (string Start, string Reason)[] JustifiedUnknown =
    [
        ("DO $EF$", "EF creates a schema if it is missing: a catalog change with no table"),
        ("IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL", "EF creates its own history table on the first migration"),
        ("CREATE EXTENSION", "an extension holds no rows"),
        ("DROP SEQUENCE", "a sequence holds no rows"),
        ("ALTER SEQUENCE", "a sequence holds no rows"),
        ("CREATE SEQUENCE", "a sequence holds no rows (SQL Server)"),
        ("ALTER TABLE \"CatalogType\" ALTER COLUMN \"Id\" ADD GENERATED", "an identity on a column, not a type change: no rule for it yet"),
        ("ALTER TABLE \"CatalogBrand\" ALTER COLUMN \"Id\" ADD GENERATED", "an identity on a column, not a type change: no rule for it yet"),
        ("ALTER TABLE \"Catalog\" ALTER COLUMN \"Id\" ADD GENERATED", "an identity on a column, not a type change: no rule for it yet"),
    ];

    private static IEnumerable<(string Script, MigrationStatement Statement)> Statements(string project, string context)
    {
        foreach (var file in Migrations(project, context))
        {
            var script = File.ReadAllText(file);
            foreach (var statement in DdlClassifier.Classify(script, DialectOf(project)))
                yield return (Path.GetFileNameWithoutExtension(file), statement);
        }
    }

    [Theory]
    [MemberData(nameof(Contexts))]
    public void EveryStatement_IsRecognized_OrKeptUnknownForAReason(string project, string context)
    {
        foreach (var (migration, statement) in Statements(project, context).Where(s => s.Statement.Kind == MigrationOperationKind.Unknown))
        {
            var text = statement.RawSql.TrimStart('\uFEFF', ' ', '\r', '\n');
            JustifiedUnknown.Should().Contain(j => text.StartsWith(j.Start, StringComparison.OrdinalIgnoreCase),
                $"{project}/{context}/{migration} has a statement dblens does not recognize: {text}");
        }
    }

    [Fact]
    public void TheCorpus_HoldsBothDialectsAndEveryContext()
    {
        var contexts = Contexts().Select(c => $"{c[0]}/{c[1]}").Cast<string>().ToList();

        contexts.Should().Equal(
            "eShop/ApplicationDbContext", "eShop/CatalogContext", "eShop/OrderingContext", "eShop/WebhooksContext",
            "eShopOnWeb/AppIdentityDbContext", "eShopOnWeb/CatalogContext");
    }

    /// <summary>
    /// Every migration, on tables of 5 million rows, as "kind object | rule | severity" lines. The file is the golden:
    /// the severities were read from the engine, not decided, and are marked "to review" until a person has gone
    /// through them. DBLENS_UPDATE_GOLDEN=1 rewrites it.
    /// </summary>
    [Fact]
    public void OnLargeTables_TheSeveritiesAreTheGolden()
    {
        var actual = new List<string>();
        foreach (var args in Contexts())
        {
            var project = (string)args[0];
            var context = (string)args[1];
            var dialect = DialectOf(project);
            var schema = DefaultSchema(dialect);
            foreach (var file in Migrations(project, context))
            {
                var script = File.ReadAllText(file);
                var statements = DdlClassifier.Classify(script, dialect);
                // A table the script creates is not in the catalog the check reads, and has no rows.
                var created = statements.Where(s => s.Kind == MigrationOperationKind.CreateTable).Select(s => (s.Schema ?? schema, s.Table!)).ToHashSet();
                var tables = statements.Where(s => s.Table is not null).Select(s => (s.Schema ?? schema, s.Table!)).Distinct()
                    .Where(t => !created.Contains(t))
                    .ToDictionary(t => t, t => new MigrationTableContext(t.Item1, t.Item2, 5_000_000, 1_000_000_000, 0));
                var result = MigrationSafetyEngine.Analyze(statements, tables, new CheckMigrationSafetyRequest(script, schema), dialect);

                actual.Add($"## {project}/{context}/{Path.GetFileNameWithoutExtension(file)}");
                actual.AddRange(result.Findings.Where(f => f.RuleId != MigrationRuleIds.Summary)
                    .Select(f => $"{f.Metadata!["kind"]} {f.Metadata["object"]} | {f.RuleId} | {f.Severity}"));
            }
        }

        var path = Path.Combine(Folder, "golden.txt");
        var text = Header + string.Join("\n", actual) + "\n";
        if (Environment.GetEnvironmentVariable("DBLENS_UPDATE_GOLDEN") == "1")
        {
            var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "ExternalCorpus", "golden.txt"));
            File.WriteAllText(source, text);
            return;
        }

        File.ReadAllText(path).Replace("\r\n", "\n").Should().Be(text);
    }

    [Fact]
    public void AnIdentityColumnOnAnExistingTable_IsNoRewrite()
    {
        var script = File.ReadAllText(Migrations("eShop", "CatalogContext").Single(f => f.Contains("RemoveHiLo")));

        var result = MigrationSafetyEngine.Analyze(
            DdlClassifier.Classify(script, DatabaseDialect.PostgreSql),
            new Dictionary<(string, string), MigrationTableContext>(), new CheckMigrationSafetyRequest(script, "public"), DatabaseDialect.PostgreSql);

        result.Findings.Should().NotContain(f => f.RuleId == MigrationRuleIds.TableRewrite);
    }
}

/// <summary>The scripts are real: each context's migrations run, in order, on an empty scratch database.</summary>
[Collection(GroundTruthDatabases.Name)]
public sealed class MigrationExternalCorpusApplyTests
{
    [SkippableFact]
    public async Task EShop_RunsOnPostgreSql()
    {
        Skip.IfNot(await PostgresAdmin.IsReachableAsync(), TestSkip.Reason);
        // CatalogContext is left out: its first migration creates the pgvector extension, which the demo image does not have.
        foreach (var context in new[] { "ApplicationDbContext", "OrderingContext", "WebhooksContext" })
        {
            var database = "dblens_ext_" + context.ToLowerInvariant();
            await PostgresAdmin.RecreateAsync(database);
            try
            {
                foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ExternalCorpus", "eShop", context), "*.sql").OrderBy(f => f, StringComparer.Ordinal))
                    await PostgresAdmin.ExecuteAsync(PostgresAdmin.On(database), File.ReadAllText(file));
            }
            finally
            {
                await PostgresAdmin.DropAsync(database);
            }
        }
    }

    [SkippableFact]
    public async Task EShopOnWeb_RunsOnSqlServer()
    {
        Skip.IfNot(await SqlServerAdmin.IsReachableAsync(), TestSkip.Reason);
        foreach (var context in new[] { "AppIdentityDbContext", "CatalogContext" })
        {
            var database = "dblens_ext_" + context.ToLowerInvariant();
            await SqlServerAdmin.RecreateAsync(database);
            try
            {
                foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ExternalCorpus", "eShopOnWeb", context), "*.sql").OrderBy(f => f, StringComparer.Ordinal))
                    await SqlServerAdmin.ExecuteScriptAsync(SqlServerAdmin.On(database), File.ReadAllText(file));
            }
            finally
            {
                await SqlServerAdmin.DropAsync(database);
            }
        }
    }
}
