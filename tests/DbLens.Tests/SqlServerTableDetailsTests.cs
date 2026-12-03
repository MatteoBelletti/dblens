using DbLens.Core.Models;
using DbLens.SqlServer;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for SqlServerInspector.GetTableDetailsAsync.
/// Requires the dblens-sqlserver container to be running (docker-compose up sqlserver).
/// Skipped automatically when SQL Server is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class SqlServerTableDetailsTests(SqlServerFixture fixture) : TableDetailsTestsBase(fixture), IClassFixture<SqlServerFixture>
{
    private readonly SqlServerFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_EmailColumn_IsNvarcharNotNullable()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var email = result.Tables[0].Columns.Single(c => c.Name == "email");
        email.DataType.Should().Be("nvarchar");
        email.IsNullable.Should().BeFalse();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_ForeignKeyOnDelete_IsNormalizedString()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["orders"]));

        var fkToUsers = result.Tables[0].ForeignKeysOutgoing
            .Single(fk => fk.ToTable == "users");

        fkToUsers.OnDelete.Should().NotContain("_",
            "on_delete should replace underscores: NO_ACTION → NO ACTION");
        fkToUsers.OnDelete.Should().BeOneOf(
            "NO ACTION", "CASCADE", "SET NULL", "SET DEFAULT", "RESTRICT");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Categories_SelfReferentialFk()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["categories"]));

        var t = result.Tables[0];
        t.ForeignKeysOutgoing.Should().ContainSingle(fk => fk.ToTable == "categories");
        t.ForeignKeysIncoming.Should().ContainSingle(fk => fk.FromTable == "categories");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Products_HasDecimalPriceColumn()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["products"]));

        var price = result.Tables[0].Columns.Single(c => c.Name == "price");
        price.DataType.Should().BeOneOf("decimal", "numeric");
        price.NumericPrecision.Should().Be(10);
        price.NumericScale.Should().Be(2);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_UniqueConstraints_AreInUniqueConstraintsNotIndexes()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // users.email has a UNIQUE constraint in SQL Server schema
        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var t = result.Tables[0];
        // email unique constraint goes to uniqueConstraints, not to indexes
        t.UniqueConstraints.Should().Contain(uc => uc.Columns.Contains("email"));
        t.Indexes.Should().NotContain(i => !i.IsPrimary && i.IsUnique && i.Columns.Contains("email"),
            "unique constraint indexes must not appear in the indexes list");
    }
}
