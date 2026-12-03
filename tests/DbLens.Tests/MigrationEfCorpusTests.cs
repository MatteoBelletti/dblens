using System.Text.RegularExpressions;
using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// The EF Core corpus: the script `dotnet ef migrations script` writes for samples/DemoShop.EfCore's ShopStage=3
/// model, once per EF Core major and provider (scripts/generate-ef-fixtures.sh). It is the reference for what the
/// classifier must recognize: a statement EF writes that comes back Unknown is a gap, and a statement asserted as
/// Unknown here is one that stays unrecognized on purpose.
/// </summary>
public sealed class MigrationEfCorpusTests
{
    private const MigrationOperationKind Unknown = MigrationOperationKind.Unknown;

    // (kind, schema, table, object), in script order. SQL Server's names for the variables EF reads default constraints into
    // are numbered (@var, @var1...; EF 8 also starts at @var0): they are compared as @var.
    private static (MigrationOperationKind, string?, string?, string?) Op(MigrationOperationKind kind, string? table, string? name, string? schema = "shop") =>
        (kind, schema, table, name);

    private static readonly (MigrationOperationKind, string?, string?, string?)[] PostgresScript =
    [
        // migrationBuilder.Sql: the script holds the text as written. An UPDATE is a data change, reported as one.
        Op(MigrationOperationKind.UpdateRows, "orders", "orders"),
        Op(MigrationOperationKind.DropConstraint, "categories", "FK_categories_categories_parent_id"),
        Op(MigrationOperationKind.DropConstraint, "products", "FK_products_categories_category_id"),
        Op(MigrationOperationKind.DropIndex, null, "ix_products_sku"),
        Op(MigrationOperationKind.DropIndex, null, "ix_orders_status"),
        Op(MigrationOperationKind.DropIndex, null, "IX_orders_user_id"),
        Op(MigrationOperationKind.DropConstraint, "categories", "PK_categories"),
        Op(MigrationOperationKind.DropIndex, null, "IX_categories_parent_id"),
        Op(MigrationOperationKind.DropColumn, "products", "stock"),
        Op(MigrationOperationKind.RenameTable, "categories", "categories"),
        Op(MigrationOperationKind.RenameColumn, "users", "phone"),
        Op(MigrationOperationKind.CreateSequence, null, "order_numbers"),
        Op(MigrationOperationKind.AlterColumnType, "products", "name"),
        // The UPDATE EF writes before it makes a column NOT NULL.
        Op(MigrationOperationKind.UpdateRows, "products", "products"),
        Op(MigrationOperationKind.SetNotNull, "products", "category_id"),
        Op(MigrationOperationKind.SetColumnDefault, "products", "category_id"),
        Op(MigrationOperationKind.AddColumn, "products", "description"),
        Op(MigrationOperationKind.AlterColumnType, "orders", "status"),
        Op(MigrationOperationKind.AddColumn, "orders", "currency"),
        Op(MigrationOperationKind.AddColumn, "orders", "is_gift"),
        Op(MigrationOperationKind.AddColumn, "orders", "priority"),
        Op(MigrationOperationKind.AddColumn, "orders", "shipped_by_id"),
        Op(MigrationOperationKind.AlterColumnType, "order_items", "quantity"),
        Op(MigrationOperationKind.AddColumn, "order_items", "line_total"),
        Op(MigrationOperationKind.AddPrimaryKey, "product_categories", "PK_product_categories"),
        Op(MigrationOperationKind.CreateIndex, "products", "ix_products_sku"),
        Op(MigrationOperationKind.AddCheckConstraint, "products", "ck_products_price"),
        Op(MigrationOperationKind.CreateIndex, "orders", "ix_orders_open"),
        Op(MigrationOperationKind.CreateIndex, "orders", "IX_orders_shipped_by_id"),
        Op(MigrationOperationKind.CreateIndex, "orders", "ix_orders_user_created"),
        Op(MigrationOperationKind.CreateIndex, "product_categories", "IX_product_categories_name"),
        Op(MigrationOperationKind.AddForeignKey, "orders", "FK_orders_users_shipped_by_id"),
        Op(MigrationOperationKind.AddForeignKey, "products", "FK_products_product_categories_category_id"),
    ];

    private static readonly (MigrationOperationKind, string?, string?, string?)[] SqlServerScript =
    [
        Op(MigrationOperationKind.UpdateRows, "orders", "orders"),
        Op(MigrationOperationKind.DropConstraint, "categories", "FK_categories_categories_parent_id"),
        Op(MigrationOperationKind.DropConstraint, "products", "FK_products_categories_category_id"),
        // DROP INDEX [ix] ON [schema].[table]: the classifier reads the index and not the table it is on.
        Op(MigrationOperationKind.DropIndex, null, "ix_products_sku", schema: null),
        Op(MigrationOperationKind.DropIndex, null, "ix_orders_status", schema: null),
        Op(MigrationOperationKind.DropIndex, null, "IX_orders_user_id", schema: null),
        Op(MigrationOperationKind.DropConstraint, "categories", "PK_categories"),
        Op(MigrationOperationKind.DropIndex, null, "IX_categories_parent_id", schema: null),
        // IF @var IS NOT NULL EXEC(N'ALTER TABLE ... DROP CONSTRAINT ' + @var): the name is only known to the server.
        Op(MigrationOperationKind.DropConstraint, "products", "@var"),
        Op(MigrationOperationKind.DropColumn, "products", "stock"),
        Op(MigrationOperationKind.RenameTable, "categories", "categories"),
        Op(MigrationOperationKind.RenameColumn, "users", "phone"),
        Op(MigrationOperationKind.CreateSequence, null, "order_numbers"),
        Op(MigrationOperationKind.DropConstraint, "products", "@var"),
        // ALTER COLUMN restates the type with the nullability, and the script does not say which one changed (the
        // column's old type is in the catalog, not in the script): with NOT NULL it is read as SET NOT NULL, here
        // for a widened nvarchar and below for a narrowed one and for int to bigint.
        Op(MigrationOperationKind.SetNotNull, "products", "name"),
        Op(MigrationOperationKind.DropIndex, null, "IX_products_category_id", schema: null),
        Op(MigrationOperationKind.DropConstraint, "products", "@var"),
        Op(MigrationOperationKind.UpdateRows, "products", "products"),
        Op(MigrationOperationKind.SetNotNull, "products", "category_id"),
        Op(MigrationOperationKind.SetColumnDefault, "products", "category_id"),
        Op(MigrationOperationKind.CreateIndex, "products", "IX_products_category_id"),
        Op(MigrationOperationKind.AddColumn, "products", "description"),
        Op(MigrationOperationKind.DropConstraint, "orders", "@var"),
        Op(MigrationOperationKind.SetNotNull, "orders", "status"),
        Op(MigrationOperationKind.AddColumn, "orders", "currency"),
        Op(MigrationOperationKind.AddColumn, "orders", "is_gift"),
        Op(MigrationOperationKind.AddColumn, "orders", "priority"),
        Op(MigrationOperationKind.AddColumn, "orders", "shipped_by_id"),
        Op(MigrationOperationKind.DropConstraint, "order_items", "@var"),
        Op(MigrationOperationKind.SetNotNull, "order_items", "quantity"),
        Op(MigrationOperationKind.AddColumn, "order_items", "discounted_total"),
        Op(MigrationOperationKind.AddColumn, "order_items", "line_total"),
        Op(MigrationOperationKind.AddPrimaryKey, "product_categories", "PK_product_categories"),
        Op(MigrationOperationKind.CreateIndex, "products", "ix_products_sku"),
        Op(MigrationOperationKind.AddCheckConstraint, "products", "ck_products_price"),
        Op(MigrationOperationKind.CreateIndex, "orders", "ix_orders_open"),
        Op(MigrationOperationKind.CreateIndex, "orders", "IX_orders_shipped_by_id"),
        Op(MigrationOperationKind.CreateIndex, "orders", "ix_orders_user_created"),
        Op(MigrationOperationKind.CreateIndex, "product_categories", "IX_product_categories_name"),
        Op(MigrationOperationKind.AddForeignKey, "orders", "FK_orders_users_shipped_by_id"),
        Op(MigrationOperationKind.AddForeignKey, "products", "FK_products_product_categories_category_id"),
    ];

    // Findings on tables of 5 million rows, as (kind, object, rule, severity). What the script does that is cheap, or
    // not a lock, has none: the sequence, the defaults, the nullable and virtual columns, the drops of constraints and indexes.
    private static readonly (MigrationOperationKind, string, string, Severity)[] PostgresFindings =
    [
        (MigrationOperationKind.UpdateRows, "orders", MigrationRuleIds.DataBackfill, Severity.Medium),
        (MigrationOperationKind.DropColumn, "stock", MigrationRuleIds.Destructive, Severity.Critical),
        (MigrationOperationKind.RenameTable, "categories", MigrationRuleIds.BlockingLock, Severity.Medium),
        (MigrationOperationKind.RenameColumn, "phone", MigrationRuleIds.BlockingLock, Severity.Medium),
        (MigrationOperationKind.AlterColumnType, "name", MigrationRuleIds.TableRewrite, Severity.Critical),
        (MigrationOperationKind.UpdateRows, "products", MigrationRuleIds.DataBackfill, Severity.Medium),
        (MigrationOperationKind.SetNotNull, "category_id", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.AlterColumnType, "status", MigrationRuleIds.TableRewrite, Severity.Critical),
        (MigrationOperationKind.AlterColumnType, "quantity", MigrationRuleIds.TableRewrite, Severity.Critical),
        (MigrationOperationKind.AddColumn, "line_total", MigrationRuleIds.TableRewrite, Severity.Critical),
        (MigrationOperationKind.AddPrimaryKey, "PK_product_categories", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_products_sku", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.AddCheckConstraint, "ck_products_price", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_orders_open", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "IX_orders_shipped_by_id", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_orders_user_created", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "IX_product_categories_name", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.AddForeignKey, "FK_orders_users_shipped_by_id", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
        (MigrationOperationKind.AddForeignKey, "FK_products_product_categories_category_id", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
    ];

    // The three ALTER COLUMN ... NOT NULL are read as SET NOT NULL (above), so none of them is a rewrite here, and the
    // PERSISTED column is: the virtual one is not.
    private static readonly (MigrationOperationKind, string, string, Severity)[] SqlServerFindings =
    [
        (MigrationOperationKind.UpdateRows, "orders", MigrationRuleIds.DataBackfill, Severity.Medium),
        (MigrationOperationKind.DropColumn, "stock", MigrationRuleIds.Destructive, Severity.Critical),
        (MigrationOperationKind.RenameTable, "categories", MigrationRuleIds.BlockingLock, Severity.Medium),
        (MigrationOperationKind.RenameColumn, "phone", MigrationRuleIds.BlockingLock, Severity.Medium),
        (MigrationOperationKind.SetNotNull, "name", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.UpdateRows, "products", MigrationRuleIds.DataBackfill, Severity.Medium),
        (MigrationOperationKind.SetNotNull, "category_id", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.CreateIndex, "IX_products_category_id", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.SetNotNull, "status", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.SetNotNull, "quantity", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.AddColumn, "line_total", MigrationRuleIds.TableRewrite, Severity.Critical),
        (MigrationOperationKind.AddPrimaryKey, "PK_product_categories", MigrationRuleIds.BlockingLock, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_products_sku", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.AddCheckConstraint, "ck_products_price", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_orders_open", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "IX_orders_shipped_by_id", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "ix_orders_user_created", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.CreateIndex, "IX_product_categories_name", MigrationRuleIds.IndexNotConcurrent, Severity.High),
        (MigrationOperationKind.AddForeignKey, "FK_orders_users_shipped_by_id", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
        (MigrationOperationKind.AddForeignKey, "FK_products_product_categories_category_id", MigrationRuleIds.UnvalidatedConstraint, Severity.High),
    ];

    private static (IReadOnlyList<MigrationStatement> Statements, string Script, DatabaseDialect Dialect) Read(int major, string provider)
    {
        var dialect = Enum.Parse<DatabaseDialect>(provider);
        var script = File.ReadAllText(Path.Combine(EfScripts.Folder(provider, major), "EfOperations.sql"));
        return (DdlClassifier.Classify(script, dialect), script, dialect);
    }

    [Theory]
    [InlineData(8, "PostgreSql")]
    [InlineData(9, "PostgreSql")]
    [InlineData(10, "PostgreSql")]
    [InlineData(8, "SqlServer")]
    [InlineData(9, "SqlServer")]
    [InlineData(10, "SqlServer")]
    public void EveryStatementEfWrites_IsClassified(int major, string provider)
    {
        var (statements, script, _) = Read(major, provider);

        statements.Select(s => (s.Kind, s.Schema, s.Table, s.ObjectName is null ? null : Regex.Replace(s.ObjectName, @"^@var\d*$", "@var")))
            .Should().Equal(provider == "PostgreSql" ? PostgresScript : SqlServerScript);
        statements.Should().NotContain(s => s.Kind == Unknown);
        statements.Should().OnlyContain(s => script.Contains(s.RawSql));
    }

    [Theory]
    [InlineData(8, "PostgreSql")]
    [InlineData(9, "PostgreSql")]
    [InlineData(10, "PostgreSql")]
    [InlineData(8, "SqlServer")]
    [InlineData(9, "SqlServer")]
    [InlineData(10, "SqlServer")]
    public void OnLargeTables_TheSizeDependentOperationsAreReported(int major, string provider)
    {
        var (statements, script, dialect) = Read(major, provider);
        var tables = new[] { "users", "categories", "product_categories", "products", "orders", "order_items" }
            .ToDictionary(name => ("shop", name), name => new MigrationTableContext("shop", name, 5_000_000, 1_000_000_000, 0));

        var result = MigrationSafetyEngine.Analyze(statements, tables, new CheckMigrationSafetyRequest(script, "shop"), dialect);

        result.Findings.Where(f => f.RuleId != MigrationRuleIds.Summary)
            .Select(f => (Enum.Parse<MigrationOperationKind>((string)f.Metadata!["kind"]), (string)f.Metadata["object"], f.RuleId, f.Severity))
            .Should().Equal(provider == "PostgreSql" ? PostgresFindings : SqlServerFindings);
        result.Caveats.Should().NotContain(c => c.Contains("not recognized"));
    }

    [Fact]
    public void ABackfillWithoutItsSemicolon_DoesNotHideTheOperationBehindIt()
    {
        var statements = DdlClassifier.Classify(
            "UPDATE shop.orders SET status = 'new' WHERE status IS NULL\n\nALTER TABLE shop.orders DROP COLUMN note;\n",
            DatabaseDialect.PostgreSql);

        statements.Select(s => s.Kind).Should().Equal(MigrationOperationKind.UpdateRows, MigrationOperationKind.DropColumn);
    }

    [Theory]
    [InlineData("ALTER TABLE t\n\nDROP COLUMN x;", "DropColumn")]
    [InlineData("ALTER TABLE t ADD a int,\n\n  DROP COLUMN b;", "AddColumn,DropColumn")]
    [InlineData("ALTER TABLE shop.orders\n\n  ALTER COLUMN total TYPE bigint;", "AlterColumnType")]
    [InlineData("ALTER TABLE shop.orders\n\n  ALTER total TYPE bigint;", "AlterColumnType")]
    [InlineData("CREATE TABLE t (\n  a int,\n\n  DROP int\n);", "CreateTable")]
    public void ABlankLineInsideADdlStatement_IsNotWhereItEnds(string script, string kinds) =>
        string.Join(",", DdlClassifier.Classify(script, DatabaseDialect.PostgreSql).Select(s => s.Kind)).Should().Be(kinds);

    [Theory]
    [InlineData("ALTER TABLE shop.a ADD x int\n\nALTER TABLE shop.b DROP COLUMN y;", MigrationOperationKind.AddColumn, MigrationOperationKind.DropColumn)]
    [InlineData("CREATE VIEW v AS SELECT 1\n\nDROP TABLE shop.t;", Unknown, MigrationOperationKind.DropTable)]
    [InlineData("SELECT setval('s', 1)\n\nDROP TABLE shop.t;", Unknown, MigrationOperationKind.DropTable)]
    [InlineData("DO $$ BEGIN PERFORM 1; END $$\n\nTRUNCATE TABLE shop.t;", Unknown, MigrationOperationKind.TruncateTable)]
    public void AStatementWithoutItsSemicolon_DoesNotHideTheOneAfterIt(string script, MigrationOperationKind first, MigrationOperationKind second) =>
        DdlClassifier.Classify(script, DatabaseDialect.PostgreSql).Select(s => s.Kind).Should().Equal(first, second);

    [Fact]
    public void ABlankLineInsideAStringOrParentheses_IsNotWhereADataChangeEnds()
    {
        var script = "UPDATE t SET a = 'x\n\nDROP TABLE y' WHERE b IN (1,\n\nDROP);";

        DdlClassifier.Classify(script, DatabaseDialect.PostgreSql).Should().ContainSingle().Which.Kind.Should().Be(MigrationOperationKind.UpdateRows);
    }

    [Theory]
    [InlineData("ALTER TABLE [dbo].[t] ADD [c] bigint NOT NULL DEFAULT CAST(0 AS bigint)", false)]
    [InlineData("ALTER TABLE [dbo].[t] ADD [c] nvarchar(3) NOT NULL DEFAULT CAST(N'EUR' AS nvarchar(3))", false)]
    [InlineData("ALTER TABLE [dbo].[t] ADD [c] date NOT NULL DEFAULT CAST(GETDATE() AS date)", true)]
    [InlineData("ALTER TABLE [dbo].[t] ADD [c] uniqueidentifier NOT NULL DEFAULT NEWID()", true)]
    public void AConversionOfALiteralIsAConstantDefault_AnyOtherCallIsNot(string sql, bool volatileDefault) =>
        DdlClassifier.Classify(sql, DatabaseDialect.SqlServer).Should().ContainSingle().Which.HasVolatileDefault.Should().Be(volatileDefault);

    [Theory]
    [InlineData("ALTER TABLE [dbo].[t] ADD DEFAULT 0 FOR [c]", "c")]
    [InlineData("ALTER TABLE [dbo].[t] ADD CONSTRAINT [df_t_c] DEFAULT N'x' FOR [c] WITH VALUES", "c")]
    public void ASqlServerDefaultIsADefault_NotAColumnNamedDefault(string sql, string column)
    {
        var statement = DdlClassifier.Classify(sql, DatabaseDialect.SqlServer).Should().ContainSingle().Subject;

        (statement.Kind, statement.ObjectName).Should().Be((MigrationOperationKind.SetColumnDefault, column));
    }

    [Theory]
    [InlineData("EXEC sp_rename N'[dbo].[t]', N'u'", MigrationOperationKind.RenameTable, "dbo", "t", "t")]
    [InlineData("EXECUTE sp_rename N'[dbo].[t]', N'u', 'OBJECT'", MigrationOperationKind.RenameTable, "dbo", "t", "t")]
    [InlineData("EXEC sp_rename N'[t]', N'u', N'OBJECT'", MigrationOperationKind.RenameTable, null, "t", "t")]
    [InlineData("EXEC sp_rename N'[dbo].[t].[a]', N'b', N'COLUMN'", MigrationOperationKind.RenameColumn, "dbo", "t", "a")]
    [InlineData("EXEC sp_rename N't.a', N'b', 'COLUMN'", MigrationOperationKind.RenameColumn, null, "t", "a")]
    // An index is renamed the same way and has no kind of its own.
    [InlineData("EXEC sp_rename N'[dbo].[t].[ix]', N'ix2', N'INDEX'", Unknown, null, null, null)]
    public void SpRename_IsARenameOfATableOrAColumn(string sql, MigrationOperationKind kind, string? schema, string? table, string? name)
    {
        var statement = DdlClassifier.Classify(sql, DatabaseDialect.SqlServer).Should().ContainSingle().Subject;

        (statement.Kind, statement.Schema, statement.Table, statement.ObjectName).Should().Be((kind, schema, table, name));
    }

    [Fact]
    public void ANamedConstraintOfAnotherKind_IsNotAColumn() =>
        DdlClassifier.Classify("ALTER TABLE t ADD CONSTRAINT x EXCLUDE USING gist (c WITH =)", DatabaseDialect.PostgreSql)
            .Should().ContainSingle().Which.Kind.Should().Be(Unknown);

    [Theory]
    [InlineData("ALTER TABLE t ADD c numeric GENERATED ALWAYS AS (a * b) STORED NOT NULL", DatabaseDialect.PostgreSql, true, false)]
    [InlineData("ALTER TABLE t ADD [c] AS a * b PERSISTED NOT NULL", DatabaseDialect.SqlServer, true, false)]
    [InlineData("ALTER TABLE t ADD [c] AS a * b", DatabaseDialect.SqlServer, false, false)]
    public void AComputedColumn_IsARewriteOnlyWhenItIsStored(string sql, DatabaseDialect dialect, bool stored, bool notNull)
    {
        var statement = DdlClassifier.Classify(sql, dialect).Should().ContainSingle().Subject;

        (statement.Kind, statement.IsStoredComputed, statement.IsNotNull).Should().Be((MigrationOperationKind.AddColumn, stored, notNull));
    }
}
