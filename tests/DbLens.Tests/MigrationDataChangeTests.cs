using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using DbLens.Core.Models;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>An UPDATE or DELETE in a migration: recognized as a data change, weighted by the size of the table.</summary>
public sealed class MigrationDataChangeTests
{
    private static CheckMigrationSafetyResult Analyze(string ddl, DatabaseDialect dialect, long? rows)
    {
        Dictionary<(string, string), MigrationTableContext> tables = rows is null ? [] : new() { [("shop", "t")] = new("shop", "t", rows, 1_000_000_000, 0) };
        return MigrationSafetyEngine.Analyze(DdlClassifier.Classify(ddl, dialect), tables, new CheckMigrationSafetyRequest(ddl, "shop"), dialect);
    }

    [Theory]
    [InlineData("UPDATE shop.t SET a = 1", DatabaseDialect.PostgreSql, MigrationOperationKind.UpdateRows, false)]
    [InlineData("UPDATE shop.t SET a = 1 WHERE b IS NULL", DatabaseDialect.PostgreSql, MigrationOperationKind.UpdateRows, true)]
    [InlineData("UPDATE ONLY shop.t AS x SET a = (SELECT max(b) FROM shop.u WHERE u.k = x.k)", DatabaseDialect.PostgreSql, MigrationOperationKind.UpdateRows, false)]
    [InlineData("UPDATE shop.t SET a = 'x where y'", DatabaseDialect.PostgreSql, MigrationOperationKind.UpdateRows, false)]
    [InlineData("UPDATE shop.t SET a = 1 -- where b\n", DatabaseDialect.PostgreSql, MigrationOperationKind.UpdateRows, false)]
    [InlineData("UPDATE [shop].[t] SET [a] = 1 WHERE [b] IS NULL;", DatabaseDialect.SqlServer, MigrationOperationKind.UpdateRows, true)]
    [InlineData("DELETE FROM shop.t", DatabaseDialect.PostgreSql, MigrationOperationKind.DeleteRows, false)]
    [InlineData("DELETE FROM shop.t WHERE id < 10", DatabaseDialect.PostgreSql, MigrationOperationKind.DeleteRows, true)]
    [InlineData("DELETE FROM [shop].[t] WHERE [id] IN (SELECT [id] FROM [shop].[u])", DatabaseDialect.SqlServer, MigrationOperationKind.DeleteRows, true)]
    public void AnUpdateOrDelete_IsRecognized_WithItsTable_AndWhetherItHasAWhere(string ddl, DatabaseDialect dialect, MigrationOperationKind kind, bool hasWhere)
    {
        var statement = DdlClassifier.Classify(ddl, dialect).Single();

        statement.Kind.Should().Be(kind);
        statement.Table.Should().Be("t");
        statement.Schema.Should().Be("shop");
        statement.HasWhere.Should().Be(hasWhere);
    }

    [Fact]
    public void TheAliasOfAFromClause_IsResolvedToItsTable()
    {
        var update = DdlClassifier.Classify("UPDATE p SET p.a = 1 FROM [shop].[t] p INNER JOIN [shop].[u] ON 1 = 1", DatabaseDialect.SqlServer).Single();
        var delete = DdlClassifier.Classify("DELETE FROM p FROM shop.t AS p WHERE p.a = 1", DatabaseDialect.SqlServer).Single();

        (update.Kind, update.Schema, update.Table, update.HasWhere).Should().Be((MigrationOperationKind.UpdateRows, "shop", "t", false));
        (delete.Kind, delete.Schema, delete.Table, delete.HasWhere).Should().Be((MigrationOperationKind.DeleteRows, "shop", "t", true));
    }

    [Theory]
    [InlineData("DELETE [shop].[t]", true)]
    [InlineData("DELETE [shop].[t] WHERE [a] = 1", true)]
    [InlineData("DELETE TOP (100) FROM [shop].[t]", false)]
    [InlineData("UPDATE [shop].[t] SET [a] = 1\nSELECT * FROM [shop].[u] WHERE [x] = 1", false)]
    [InlineData("UPDATE [shop].[t] SET [a] = 1\nIF @@ROWCOUNT = 0 PRINT 'none'", false)]
    public void ARunTogetherStatement_IsNotTakenForTheDataChangeAlone(string ddl, bool recognized) =>
        DdlClassifier.Classify(ddl, DatabaseDialect.SqlServer).Select(s => s.Kind)
            .Should().Contain(k => (k == MigrationOperationKind.DeleteRows || k == MigrationOperationKind.UpdateRows) == recognized);

    [Theory]
    [InlineData("INSERT INTO shop.t (a) VALUES (1)")]
    [InlineData("MERGE INTO shop.t USING shop.u ON 1 = 1 WHEN MATCHED THEN DELETE")]
    public void OtherDataStatements_StayUnrecognized(string ddl) =>
        DdlClassifier.Classify(ddl, DatabaseDialect.PostgreSql).Select(s => s.Kind).Should().Contain(MigrationOperationKind.Unknown);

    [Theory]
    [InlineData("UPDATE shop.t SET a = 1", 5_000_000L, Severity.High)]
    [InlineData("UPDATE shop.t SET a = 1 WHERE a IS NULL", 5_000_000L, Severity.Medium)]
    [InlineData("DELETE FROM shop.t", 5_000_000L, Severity.High)]
    [InlineData("UPDATE shop.t SET a = 1", 1_000L, Severity.Low)]
    [InlineData("UPDATE shop.t SET a = 1", null, Severity.Low)]
    public void ABackfill_IsWeightedBySize_AndSaysToBatchItOutsideTheMigration(string ddl, long? rows, Severity severity)
    {
        var result = Analyze(ddl, DatabaseDialect.PostgreSql, rows);

        var finding = result.Findings.Single(f => f.RuleId != MigrationRuleIds.Summary);
        finding.RuleId.Should().Be(MigrationRuleIds.DataBackfill);
        finding.Severity.Should().Be(severity);
        finding.Description.Should().Contain("batches").And.Contain("separate step");
        result.Caveats.Should().NotContain(c => c.Contains("not recognized"));
    }

    [Fact]
    public void TheBookkeepingOfEf_IsStillNotAStatement()
    {
        var statements = DdlClassifier.Classify(
            "DELETE FROM shop.\"__EFMigrationsHistory\" WHERE \"MigrationId\" = '20250101000000_X';",
            DatabaseDialect.PostgreSql);

        statements.Should().BeEmpty();
    }
}
