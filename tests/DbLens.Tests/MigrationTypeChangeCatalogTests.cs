using DbLens.Core.Analysis;
using DbLens.Core.Analysis.Migration;
using FluentAssertions;
using Xunit;

namespace DbLens.Tests;

/// <summary>
/// A type change checked against the real catalog: the type the inspector reads for the column, in the form the
/// engine compares. The columns are the demo's <c>users</c>, which both dialects have.
/// </summary>
public abstract class MigrationTypeChangeCatalogTestsBase(IDatabaseFixture fixture)
{
    protected IDatabaseFixture Fixture { get; } = fixture;

    private bool ShouldSkip => !Fixture.IsReachable;

    /// <summary>A statement on <c>users</c>, the rule it must raise and what it says of the type change.</summary>
    protected abstract (string Ddl, string Rule, string Change)[] Cases { get; }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task TypeChanges_AreComparedWithTheTypeTheCatalogHas()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        foreach (var (ddl, rule, change) in Cases)
        {
            var result = await Fixture.Inspector!.CheckMigrationSafetyAsync(new CheckMigrationSafetyRequest(ddl, Fixture.UserSchema));

            var finding = result.Findings.Single(f => f.RuleId != MigrationRuleIds.Summary);
            finding.RuleId.Should().Be(rule, ddl);
            finding.Metadata!["typeChange"].Should().Be(change, ddl);
            result.Caveats.Should().NotContain(c => c.Contains("could not be compared"), ddl);
        }
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AColumnTheCatalogDoesNotHave_IsAnUncomparedRewrite()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await Fixture.Inspector!.CheckMigrationSafetyAsync(new CheckMigrationSafetyRequest(MissingColumnDdl, Fixture.UserSchema));

        result.Findings.Should().Contain(f => f.RuleId == MigrationRuleIds.TableRewrite);
        result.Caveats.Should().Contain(c => c.Contains("could not be compared with the catalog"));
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task AStatementThatCollates_IsAnUncomparedRewrite()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await Fixture.Inspector!.CheckMigrationSafetyAsync(new CheckMigrationSafetyRequest(CollateDdl, Fixture.UserSchema));

        result.Findings.Should().Contain(f => f.RuleId == MigrationRuleIds.TableRewrite);
        result.Caveats.Should().Contain(c => c.Contains("could not be compared with the catalog"));
    }

    protected abstract string MissingColumnDdl { get; }

    protected abstract string CollateDdl { get; }
}

public sealed class PostgresMigrationTypeChangeCatalogTests(PostgresFixture fixture) : MigrationTypeChangeCatalogTestsBase(fixture), IClassFixture<PostgresFixture>
{
    protected override (string, string, string)[] Cases =>
    [
        ("ALTER TABLE users ALTER COLUMN phone TYPE text;", MigrationRuleIds.BlockingLock, "metadata"),
        ("ALTER TABLE users ALTER COLUMN phone TYPE varchar(40);", MigrationRuleIds.TableRewrite, "rewrite"),
        ("ALTER TABLE users ALTER COLUMN id TYPE integer;", MigrationRuleIds.TableRewrite, "rewrite"),
        ("ALTER TABLE users ALTER COLUMN id TYPE bigint;", MigrationRuleIds.BlockingLock, "metadata"),
    ];

    protected override string MissingColumnDdl => "ALTER TABLE users ALTER COLUMN nothing TYPE text;";

    protected override string CollateDdl => "ALTER TABLE users ALTER COLUMN phone TYPE text COLLATE \"C\";";
}

public sealed class SqlServerMigrationTypeChangeCatalogTests(SqlServerFixture fixture) : MigrationTypeChangeCatalogTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    protected override (string, string, string)[] Cases =>
    [
        ("ALTER TABLE dbo.users ALTER COLUMN phone nvarchar(40) NULL;", MigrationRuleIds.BlockingLock, "metadata"),
        ("ALTER TABLE dbo.users ALTER COLUMN phone nvarchar(40) NOT NULL;", MigrationRuleIds.TableRewrite, "rewrite"),
        ("ALTER TABLE dbo.users ALTER COLUMN phone nvarchar(10) NULL;", MigrationRuleIds.TableRewrite, "rewrite"),
        ("ALTER TABLE dbo.users ALTER COLUMN first_name nvarchar(100) NOT NULL;", MigrationRuleIds.BlockingLock, "metadata"),
        ("ALTER TABLE dbo.users ALTER COLUMN first_name nvarchar(200) NOT NULL;", MigrationRuleIds.BlockingLock, "metadata"),
        ("ALTER TABLE dbo.users ALTER COLUMN id int NOT NULL;", MigrationRuleIds.TableRewrite, "rewrite"),
    ];

    protected override string MissingColumnDdl => "ALTER TABLE dbo.users ALTER COLUMN nothing nvarchar(10) NULL;";

    protected override string CollateDdl => "ALTER TABLE dbo.users ALTER COLUMN phone nvarchar(20) COLLATE Latin1_General_BIN NULL;";
}
