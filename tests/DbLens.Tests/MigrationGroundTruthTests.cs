using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using FluentAssertions;
using Xunit;

namespace DbLens.Tests;

/// <summary>
/// The shop schema of the EF fixtures (EF Core 10) with rows in it, and the corpus script run on it statement by statement.
/// The databases are scratch ones, created and dropped by the fixture with the admin login: this is a test, and no path of the server.
/// </summary>
public abstract class GroundTruthFixture : IAsyncLifetime
{
    protected abstract string Provider { get; }

    protected abstract DatabaseDialect Dialect { get; }

    public bool IsReachable { get; protected set; }

    private bool _built;

    internal IReadOnlyList<GroundTruthRow> Rows { get; private set; } = [];

    protected abstract Task<bool> BuildAsync();

    private protected abstract Task<IReadOnlyList<Observed>> MeasureAsync(IReadOnlyList<GroundTruthUnit> units);

    protected abstract Task DropAsync();

    protected static string Script(string provider, string name) => EfScripts.Read(provider, name);

    public async Task InitializeAsync()
    {
        if (!(_built = await BuildAsync())) return;

        var script = Script(Provider, "EfOperations");
        var statements = DdlClassifier.Classify(script, Dialect);
        var units = MigrationGroundTruth.Units(script, statements, Dialect);
        var observed = await MeasureAsync(units);

        Rows = [.. units.Select((u, i) => new GroundTruthRow($"{u.Statement.Kind} {u.Statement.ObjectName}".Trim(), Declared.Of(u.Statement, Dialect), observed[i]))];
        IsReachable = true;
    }

    public async Task DisposeAsync()
    {
        if (_built) await DropAsync();
    }
}

public sealed class PostgresGroundTruthFixture : GroundTruthFixture
{
    private const string Database = "dblens_gt";
    public const int RowCount = 5_000;

    protected override string Provider => "PostgreSql";

    protected override DatabaseDialect Dialect => DatabaseDialect.PostgreSql;

    protected override async Task<bool> BuildAsync()
    {
        if (!await PostgresAdmin.IsReachableAsync()) return false;

        await PostgresAdmin.RecreateAsync(Database);
        foreach (var migration in new[] { "Init", "AddPayments", "DropUserDateOfBirth" })
            await PostgresAdmin.ExecuteAsync(PostgresAdmin.On(Database), Script(Provider, migration));

        await PostgresAdmin.ExecuteAsync(PostgresAdmin.On(Database), $"""
            INSERT INTO shop.categories (name) SELECT 'category ' || g FROM generate_series(1, {RowCount / 10}) g;
            INSERT INTO shop.users (email, first_name, last_name, created_at) SELECT 'u' || g || '@shop.test', 'first', 'last', now() FROM generate_series(1, {RowCount}) g;
            INSERT INTO shop.products (name, sku, price, stock, category_id) SELECT 'product ' || g, 'sku' || g, 9.5, 10, 1 + g % {RowCount / 10} FROM generate_series(1, {RowCount}) g;
            INSERT INTO shop.orders (user_id, total, status, created_at) SELECT 1 + g % {RowCount}, 10, 'paid', now() FROM generate_series(1, {RowCount}) g;
            INSERT INTO shop.order_items (order_id, product_id, quantity, unit_price) SELECT 1 + g % {RowCount}, 1 + g % {RowCount}, 1, 9.5 FROM generate_series(1, {RowCount}) g;
            """);
        return true;
    }

    private protected override Task<IReadOnlyList<Observed>> MeasureAsync(IReadOnlyList<GroundTruthUnit> units) =>
        MigrationGroundTruth.PostgresAsync(PostgresAdmin.On(Database), units);

    protected override Task DropAsync() => PostgresAdmin.DropAsync(Database);
}

public sealed class SqlServerGroundTruthFixture : GroundTruthFixture
{
    private const string Small = "dblens_gt_small";
    private const string Large = "dblens_gt_large";
    public const int SmallRows = 1_000;
    public const int LargeRows = 100_000;

    protected override string Provider => "SqlServer";

    protected override DatabaseDialect Dialect => DatabaseDialect.SqlServer;

    protected override async Task<bool> BuildAsync()
    {
        if (!await SqlServerAdmin.IsReachableAsync()) return false;

        foreach (var (database, rows) in new[] { (Small, SmallRows), (Large, LargeRows) })
        {
            await SqlServerAdmin.RecreateAsync(database);
            foreach (var migration in new[] { "Init", "AddPayments", "DropUserDateOfBirth" })
                await SqlServerAdmin.ExecuteScriptAsync(SqlServerAdmin.On(database), Script(Provider, migration));

            await SqlServerAdmin.ExecuteAsync(SqlServerAdmin.On(database), $"""
                DECLARE @n int = {rows};
                WITH numbers AS (SELECT TOP (@n) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS g FROM sys.all_objects a CROSS JOIN sys.all_objects b)
                SELECT g INTO #n FROM numbers;
                INSERT INTO shop.categories (name) SELECT 'category ' + CAST(g AS varchar(10)) FROM #n WHERE g <= @n / 10;
                INSERT INTO shop.users (email, first_name, last_name, created_at) SELECT 'u' + CAST(g AS varchar(10)) + '@shop.test', 'first', 'last', SYSDATETIMEOFFSET() FROM #n;
                INSERT INTO shop.products (name, sku, price, stock, category_id) SELECT 'product ' + CAST(g AS varchar(10)), 'sku' + CAST(g AS varchar(10)), 9.5, 10, 1 + g % (@n / 10) FROM #n;
                INSERT INTO shop.orders (user_id, total, status, created_at) SELECT 1 + g % @n, 10, 'paid', SYSDATETIMEOFFSET() FROM #n;
                INSERT INTO shop.order_items (order_id, product_id, quantity, unit_price) SELECT 1 + g % @n, 1 + g % @n, 1, 9.5 FROM #n;
                """);
        }

        return true;
    }

    private protected override Task<IReadOnlyList<Observed>> MeasureAsync(IReadOnlyList<GroundTruthUnit> units) =>
        MigrationGroundTruth.SqlServerAsync(SqlServerAdmin.On(Small), SqlServerAdmin.On(Large), units, SmallRows, LargeRows);

    protected override async Task DropAsync()
    {
        await SqlServerAdmin.DropAsync(Small);
        await SqlServerAdmin.DropAsync(Large);
    }
}

/// <summary>
/// Declared against observed, for the corpus statements. A disagreement is not fixed here: it is the list of fixes
/// the next phase starts from, and it is pinned so that the day an engine rule changes the table is updated on purpose.
/// </summary>
[Trait("Category", "GroundTruth")]
public abstract class GroundTruthTestsBase(GroundTruthFixture fixture)
{
    protected GroundTruthFixture Fixture { get; } = fixture;

    /// <summary>The table, one line per statement: "kind object | declared | observed | agreement".</summary>
    protected abstract string[] Expected { get; }

    /// <summary>
    /// Statements whose rewrite is not compared, each with the reason the bench gives. SQL Server's drops of an index or of a clustered
    /// key log the pages they free: the log grows with the table, but far less than the rows do, and that is no verdict either way.
    /// </summary>
    protected abstract string[] Excluded { get; }

    [SkippableFact]
    public void EveryStatementIsMeasured_OrExcludedWithItsReason()
    {
        Skip.IfNot(Fixture.IsReachable, TestSkip.Reason);

        Fixture.Rows.Where(r => r.Observed.Rewrite is null).Select(r => $"{r.Statement}: {r.Observed.Evidence.Split("; ").Last()}").Should().Equal(Excluded);
    }

    [SkippableFact]
    public void WhatDblensDeclares_AgainstWhatTheEngineDid_IsTheRecordedTable()
    {
        Skip.IfNot(Fixture.IsReachable, TestSkip.Reason);

        Fixture.Rows.Select(Pinned).Should().Equal(Expected);
    }

    private static string Pinned(GroundTruthRow r) =>
        $"{r.Statement} | declared {r.Declared.Rewrite}/{r.Declared.BlocksWrites} | observed {r.Observed.Rewrite}/{r.Observed.LockMode} | {r.Agreement}";

    // Measure: not run by CI. With DBLENS_MEASURE=1 it appends the table to DBLENS_GROUND_TRUTH_FILE (docs/roadmap/ground-truth.md is written from it).
    [SkippableFact]
    [Trait("Category", "Measure")]
    public void TheTable_IsWrittenWhenAsked()
    {
        Skip.IfNot(Fixture.IsReachable, TestSkip.Reason);
        Fixture.Rows.Should().NotBeEmpty();
        if (Environment.GetEnvironmentVariable("DBLENS_MEASURE") != "1" || Environment.GetEnvironmentVariable("DBLENS_GROUND_TRUTH_FILE") is not { } file) return;

        File.AppendAllLines(file,
            [$"### {Fixture.GetType().Name}", "", "| Statement | Declared | Observed | Agree |", "|---|---|---|---|",
             .. Fixture.Rows.Select(r => $"| `{r.Statement}` | {r.DeclaredText} | {r.ObservedText} | {r.Agreement} |"), "",
             .. Fixture.Rows.Select(r => $"PIN \"{Pinned(r)}\","), ""]);
    }
}

[Collection(GroundTruthDatabases.Name)]
public sealed class PostgresGroundTruthTests(PostgresGroundTruthFixture fixture) : GroundTruthTestsBase(fixture)
{
    protected override string[] Excluded => [];

    protected override string[] Expected =>
    [
        "Unknown | declared False/ | observed False/RowExclusiveLock | yes",
        "DropConstraint FK_categories_categories_parent_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropConstraint FK_products_categories_category_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropIndex ix_products_sku | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropIndex ix_orders_status | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropIndex IX_orders_user_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropConstraint PK_categories | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropIndex IX_categories_parent_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "DropColumn stock | declared False/ | observed False/AccessExclusiveLock | yes",
        "RenameTable categories | declared False/True | observed False/AccessExclusiveLock | yes",
        "RenameColumn phone | declared False/True | observed False/AccessExclusiveLock | yes",
        "CreateSequence order_numbers | declared False/ | observed False/none | yes",
        "AlterColumnType name | declared True/True | observed False/AccessExclusiveLock | no: rewrite declared yes, observed no",
        "Unknown | declared False/ | observed False/RowExclusiveLock | yes",
        "SetNotNull category_id | declared False/True | observed False/AccessExclusiveLock | yes",
        "SetColumnDefault category_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "AddColumn description | declared False/ | observed False/AccessExclusiveLock | yes",
        "AlterColumnType status | declared True/True | observed True/AccessExclusiveLock | yes",
        "AddColumn currency | declared False/ | observed False/AccessExclusiveLock | yes",
        "AddColumn is_gift | declared False/ | observed False/AccessExclusiveLock | yes",
        "AddColumn priority | declared False/ | observed False/AccessExclusiveLock | yes",
        "AddColumn shipped_by_id | declared False/ | observed False/AccessExclusiveLock | yes",
        "AlterColumnType quantity | declared True/True | observed True/AccessExclusiveLock | yes",
        "AddColumn line_total | declared True/True | observed True/AccessExclusiveLock | yes",
        "AddPrimaryKey PK_product_categories | declared False/True | observed False/AccessExclusiveLock | yes",
        "CreateIndex ix_products_sku | declared False/True | observed False/ShareLock | yes",
        "AddCheckConstraint ck_products_price | declared False/True | observed False/AccessExclusiveLock | yes",
        "CreateIndex ix_orders_open | declared False/True | observed False/ShareLock | yes",
        "CreateIndex IX_orders_shipped_by_id | declared False/True | observed False/ShareLock | yes",
        "CreateIndex ix_orders_user_created | declared False/True | observed False/ShareLock | yes",
        "CreateIndex IX_product_categories_name | declared False/True | observed False/ShareLock | yes",
        "AddForeignKey FK_orders_users_shipped_by_id | declared False/True | observed False/ShareRowExclusiveLock | yes",
        "AddForeignKey FK_products_product_categories_category_id | declared False/True | observed False/ShareRowExclusiveLock | yes",
    ];
}

[Collection(GroundTruthDatabases.Name)]
public sealed class SqlServerGroundTruthTests(SqlServerGroundTruthFixture fixture) : GroundTruthTestsBase(fixture)
{
    protected override string[] Excluded =>
    [
        "DropIndex ix_products_sku: between constant and proportional",
        "DropIndex ix_orders_status: between constant and proportional",
        "DropIndex IX_orders_user_id: between constant and proportional",
        "DropConstraint PK_categories: between constant and proportional",
        "DropIndex IX_products_category_id: between constant and proportional",
    ];

    protected override string[] Expected =>
    [
        "Unknown | declared False/ | observed False/IX | yes",
        "DropConstraint FK_categories_categories_parent_id | declared False/ | observed False/Sch-M | yes",
        "DropConstraint FK_products_categories_category_id | declared False/ | observed False/Sch-M | yes",
        "DropIndex ix_products_sku | declared False/ | observed /Sch-M | yes (rewrite not measured)",
        "DropIndex ix_orders_status | declared False/ | observed /Sch-M | yes (rewrite not measured)",
        "DropIndex IX_orders_user_id | declared False/ | observed /Sch-M | yes (rewrite not measured)",
        "DropConstraint PK_categories | declared False/ | observed /Sch-M | yes (rewrite not measured)",
        "DropIndex IX_categories_parent_id | declared False/ | observed False/Sch-M | yes",
        "DropConstraint @var | declared False/ | observed False/none | yes",
        "DropColumn stock | declared False/ | observed False/Sch-M | yes",
        "RenameTable categories | declared False/True | observed False/Sch-M | yes",
        "RenameColumn phone | declared False/True | observed False/Sch-M | yes",
        "CreateSequence order_numbers | declared False/ | observed False/none | yes",
        "DropConstraint @var1 | declared False/ | observed False/none | yes",
        "SetNotNull name | declared False/True | observed False/Sch-M | yes",
        "DropIndex IX_products_category_id | declared False/ | observed /Sch-M | yes (rewrite not measured)",
        "DropConstraint @var2 | declared False/ | observed False/none | yes",
        "Unknown | declared False/ | observed False/IX | yes",
        "SetNotNull category_id | declared False/True | observed False/Sch-M | yes",
        "SetColumnDefault category_id | declared False/ | observed False/Sch-M | yes",
        "CreateIndex IX_products_category_id | declared True/True | observed True/S+Sch-S | yes",
        "AddColumn description | declared False/ | observed True/Sch-M | no: rewrite declared no, observed yes",
        "DropConstraint @var3 | declared False/ | observed False/none | yes",
        "SetNotNull status | declared False/True | observed True/Sch-M | no: rewrite declared no, observed yes",
        "AddColumn currency | declared False/ | observed False/Sch-M | yes",
        "AddColumn is_gift | declared False/ | observed False/Sch-M | yes",
        "AddColumn priority | declared False/ | observed False/Sch-M | yes",
        "AddColumn shipped_by_id | declared False/ | observed False/Sch-M | yes",
        "DropConstraint @var4 | declared False/ | observed False/none | yes",
        "SetNotNull quantity | declared False/True | observed True/Sch-M | no: rewrite declared no, observed yes",
        "AddColumn discounted_total | declared False/ | observed False/Sch-M | yes",
        "AddColumn line_total | declared True/True | observed True/Sch-M | yes",
        "AddPrimaryKey PK_product_categories | declared True/True | observed True/Sch-M | yes",
        "CreateIndex ix_products_sku | declared True/True | observed True/S+Sch-S | yes",
        "AddCheckConstraint ck_products_price | declared False/True | observed False/Sch-M | yes",
        "CreateIndex ix_orders_open | declared True/True | observed True/S+Sch-S | yes",
        "CreateIndex IX_orders_shipped_by_id | declared True/True | observed True/S+Sch-S | yes",
        "CreateIndex ix_orders_user_created | declared True/True | observed True/S+Sch-S | yes",
        "CreateIndex IX_product_categories_name | declared True/True | observed True/S+Sch-S | yes",
        "AddForeignKey FK_orders_users_shipped_by_id | declared False/True | observed False/Sch-M | yes",
        "AddForeignKey FK_products_product_categories_category_id | declared False/True | observed False/Sch-M | yes",
    ];
}

[CollectionDefinition(Name)]
public sealed class GroundTruthDatabases : ICollectionFixture<PostgresGroundTruthFixture>, ICollectionFixture<SqlServerGroundTruthFixture>
{
    public const string Name = "GroundTruth";
}
