using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>
/// A type change compared with the type the catalog has for the column. The cases that avoid a rewrite are the entries of
/// <c>ColumnTypeChange</c>; <c>MigrationGroundTruthTests</c> runs the same changes on both servers.
/// </summary>
public sealed class MigrationTypeChangeTests
{
    private static CheckMigrationSafetyResult Analyze(
        string ddl, DatabaseDialect dialect, string? currentType, bool nullable = true, string column = "c", bool withColumns = true)
    {
        var columns = currentType is null
            ? new List<ColumnDetail>()
            : [new ColumnDetail(column, 1, currentType.Split('(')[0], currentType, nullable, null, null, null, null, false, null)];
        var context = new MigrationTableContext("shop", "t", 5_000_000, 1_000_000_000, 0, withColumns ? columns : null);

        return MigrationSafetyEngine.Analyze(
            DdlClassifier.Classify(ddl, dialect),
            new Dictionary<(string, string), MigrationTableContext> { [("shop", "t")] = context },
            new CheckMigrationSafetyRequest(ddl, "shop"),
            dialect);
    }

    private static Finding Only(CheckMigrationSafetyResult result) =>
        result.Findings.Single(f => f.RuleId != MigrationRuleIds.Summary);

    [Theory]
    [InlineData("character varying(20)", "varchar(50)", MigrationRuleIds.BlockingLock)]
    [InlineData("character varying(20)", "varchar(20)", MigrationRuleIds.BlockingLock)]
    [InlineData("character varying(20)", "varchar", MigrationRuleIds.BlockingLock)]
    [InlineData("character varying(20)", "text", MigrationRuleIds.BlockingLock)]
    [InlineData("character varying(50)", "varchar(20)", MigrationRuleIds.TableRewrite)]
    [InlineData("text", "varchar(100)", MigrationRuleIds.TableRewrite)]
    [InlineData("numeric(10,2)", "numeric(12,2)", MigrationRuleIds.BlockingLock)]
    [InlineData("numeric(10,2)", "numeric", MigrationRuleIds.BlockingLock)]
    [InlineData("numeric(10,2)", "decimal(12,2)", MigrationRuleIds.BlockingLock)]
    [InlineData("numeric(10,2)", "numeric(10,3)", MigrationRuleIds.TableRewrite)]
    [InlineData("numeric(10,2)", "numeric(8,2)", MigrationRuleIds.TableRewrite)]
    [InlineData("integer", "bigint", MigrationRuleIds.TableRewrite)]
    [InlineData("integer", "int", MigrationRuleIds.BlockingLock)]
    [InlineData("integer", "int4", MigrationRuleIds.BlockingLock)]
    [InlineData("timestamp(3) without time zone", "timestamp(6)", MigrationRuleIds.BlockingLock)]
    [InlineData("timestamp(6) without time zone", "timestamp(3)", MigrationRuleIds.TableRewrite)]
    [InlineData("timestamp(3) with time zone", "timestamptz(6)", MigrationRuleIds.BlockingLock)]
    [InlineData("timestamp without time zone", "timestamptz", MigrationRuleIds.TableRewrite)]
    public void Postgres_TypeChange_IsComparedWithTheCatalog(string current, string to, string rule)
    {
        var finding = Only(Analyze($"ALTER TABLE shop.t ALTER COLUMN c TYPE {to};", DatabaseDialect.PostgreSql, current));

        finding.RuleId.Should().Be(rule);
        finding.Metadata!["fromType"].Should().Be(current);
        finding.Metadata["typeChange"].Should().Be(rule == MigrationRuleIds.TableRewrite ? "rewrite" : "metadata");
    }

    [Fact]
    public void Postgres_Using_AlwaysRewrites()
    {
        var finding = Only(Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE varchar(50) USING upper(c);", DatabaseDialect.PostgreSql, "character varying(20)"));

        finding.RuleId.Should().Be(MigrationRuleIds.TableRewrite);
        finding.Description.Should().Contain("USING");
    }

    [Fact]
    public void ASecondChangeOfTheSameColumn_IsComparedWithWhatTheFirstMadeOfIt()
    {
        var findings = Analyze(
            "ALTER TABLE shop.t ALTER COLUMN c TYPE bigint;\nALTER TABLE shop.t ALTER COLUMN c TYPE integer;",
            DatabaseDialect.PostgreSql, "integer").Findings.Where(f => f.RuleId != MigrationRuleIds.Summary).ToList();

        findings.Select(f => f.RuleId).Should().Equal(MigrationRuleIds.TableRewrite, MigrationRuleIds.TableRewrite);
        findings[1].Metadata!["fromType"].Should().Be("bigint");
    }

    [Fact]
    public void AColumnTheScriptDropsAndAddsAgain_IsNotComparedWithTheCatalog()
    {
        var result = Analyze(
            "ALTER TABLE shop.t DROP COLUMN c;\nALTER TABLE shop.t ADD COLUMN c text;\nALTER TABLE shop.t ALTER COLUMN c TYPE text;",
            DatabaseDialect.PostgreSql, "text");

        result.Findings.Should().Contain(f => f.RuleId == MigrationRuleIds.TableRewrite);
        result.Caveats.Should().ContainSingle(c => c.Contains("could not be compared with the catalog"));
    }

    [Fact]
    public void SqlServer_TwoWideningsInARow_AreBothMetadata()
    {
        var result = Analyze(
            "ALTER TABLE [shop].[t] ALTER COLUMN [c] nvarchar(50) NULL;\nALTER TABLE [shop].[t] ALTER COLUMN [c] nvarchar(80) NULL;",
            DatabaseDialect.SqlServer, "nvarchar(20)");

        result.Findings.Where(f => f.RuleId != MigrationRuleIds.Summary).Select(f => f.Metadata!["typeChange"]).Should().Equal("metadata", "metadata");
    }

    [Fact]
    public void ARewriteNotKnownToBeAvoided_IsNotStatedAsAFact_AndAUsingIs()
    {
        var unknown = Only(Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE bigint;", DatabaseDialect.PostgreSql, "integer"));
        var using_ = Only(Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE text USING c::text;", DatabaseDialect.PostgreSql, "integer"));

        unknown.Description.Should().Contain("is not a change known to avoid a rewrite");
        using_.Description.Should().Contain("rewrites every row of the table").And.NotContain("known to avoid");
    }

    [Fact]
    public void Postgres_NoRewrite_SaysItStillTakesTheLock_AndDoesNotAdviseExpandContract()
    {
        var finding = Only(Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE text;", DatabaseDialect.PostgreSql, "character varying(20)"));

        finding.Severity.Should().Be(Severity.Low);
        finding.Description.Should().Contain("writes no row").And.Contain("ACCESS EXCLUSIVE").And.NotContain("expand-and-contract");
    }

    [Fact]
    public void Postgres_Rewrite_DropsTheGenericAdvice_AndSaysWhy()
    {
        var finding = Only(Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE bigint;", DatabaseDialect.PostgreSql, "integer"));

        finding.Severity.Should().Be(Severity.Critical);
        finding.Description.Should().Contain("integer to bigint").And.NotContain("avoids the rewrite for some type changes");
    }

    [Theory]
    [InlineData("nvarchar(20)", true, "nvarchar(50) NULL", MigrationRuleIds.BlockingLock, "metadata")]
    [InlineData("varchar(20)", true, "varchar(50) NULL", MigrationRuleIds.BlockingLock, "metadata")]
    [InlineData("nvarchar(20)", false, "nvarchar(50) NOT NULL", MigrationRuleIds.BlockingLock, "metadata")]
    [InlineData("nvarchar(20)", true, "nvarchar(50) NOT NULL", MigrationRuleIds.TableRewrite, "rewrite")]
    [InlineData("nvarchar(50)", true, "nvarchar(20) NULL", MigrationRuleIds.TableRewrite, "rewrite")]
    [InlineData("nvarchar(20)", true, "nvarchar(MAX) NULL", MigrationRuleIds.TableRewrite, "rewrite")]
    [InlineData("int", true, "bigint NULL", MigrationRuleIds.TableRewrite, "rewrite")]
    [InlineData("int", true, "int NOT NULL", MigrationRuleIds.BlockingLock, "scan")]
    [InlineData("int", false, "int NULL", MigrationRuleIds.BlockingLock, "metadata")]
    [InlineData("int", true, "int NULL", MigrationRuleIds.BlockingLock, "metadata")]
    [InlineData("int", true, "int", MigrationRuleIds.TableRewrite, "rewrite")]
    public void SqlServer_TypeChange_IsComparedWithTheCatalog(string current, bool nullable, string to, string rule, string change)
    {
        var finding = Only(Analyze($"ALTER TABLE [shop].[t] ALTER COLUMN [c] {to};", DatabaseDialect.SqlServer, current, nullable));

        finding.RuleId.Should().Be(rule);
        finding.Metadata!["typeChange"].Should().Be(change);
    }

    [Fact]
    public void SqlServer_SameTypeNotNull_NoLongerSaysTheTypeMayDiffer()
    {
        var finding = Only(Analyze("ALTER TABLE [shop].[t] ALTER COLUMN [c] int NOT NULL;", DatabaseDialect.SqlServer, "int"));

        finding.Description.Should().Contain("reads the whole table").And.NotContain("restates");
    }

    [Fact]
    public void WithoutTheColumnsOfTheCatalog_TheAnswerIsTheOneItWas()
    {
        var result = Analyze("ALTER TABLE shop.t ALTER COLUMN c TYPE text;", DatabaseDialect.PostgreSql, "character varying(20)", withColumns: false);

        Only(result).RuleId.Should().Be(MigrationRuleIds.TableRewrite);
        result.Caveats.Should().NotContain(c => c.Contains("could not be compared"));
    }

    [Theory]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN missing TYPE text;", "integer")]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c TYPE text COLLATE \"C\";", "character varying(20)")]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c TYPE text[];", "character varying(20)[]")]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c TYPE bigint[];", "integer[]")]
    public void WhenTheTypesCannotBeCompared_ItIsARewriteWithACaveat(string ddl, string current)
    {
        var result = Analyze(ddl, DatabaseDialect.PostgreSql, current);

        Only(result).RuleId.Should().Be(MigrationRuleIds.TableRewrite);
        result.Caveats.Should().ContainSingle(c => c.Contains("could not be compared with the catalog"));
    }

    [Theory]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c TYPE varchar(50);", "varchar(50)", false)]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c SET DATA TYPE varchar(50) USING c::varchar;", "varchar(50)", true)]
    [InlineData("ALTER TABLE shop.t ALTER COLUMN c TYPE numeric(12, 2) USING c::numeric", "numeric(12, 2)", true)]
    public void PostgresClassification_ReadsTheNewType(string ddl, string type, bool hasUsing)
    {
        var statement = DdlClassifier.Classify(ddl, DatabaseDialect.PostgreSql).Single();

        statement.NewType.Should().Be(type);
        statement.HasUsing.Should().Be(hasUsing);
    }

    [Theory]
    [InlineData("ALTER TABLE [shop].[t] ALTER COLUMN [c] nvarchar(50) NOT NULL;", "nvarchar(50)", true, MigrationOperationKind.SetNotNull)]
    [InlineData("ALTER TABLE [shop].[t] ALTER COLUMN [c] nvarchar(max) NULL;", "nvarchar(max)", false, MigrationOperationKind.AlterColumnType)]
    [InlineData("ALTER TABLE [shop].[t] ALTER COLUMN [c] decimal(18, 2);", "decimal(18, 2)", null, MigrationOperationKind.AlterColumnType)]
    public void SqlServerClassification_ReadsTheNewTypeAndTheNullability(string ddl, string type, bool? notNull, MigrationOperationKind kind)
    {
        var statement = DdlClassifier.Classify(ddl, DatabaseDialect.SqlServer).Single();

        statement.Kind.Should().Be(kind);
        statement.NewType.Should().Be(type);
        statement.NewNotNull.Should().Be(notNull);
    }
}
