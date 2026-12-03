using DbLens.Core.Models;
using DbLens.Postgres;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace DbLens.Tests;

/// <summary>
/// Integration tests for PostgresInspector.GetTableDetailsAsync.
/// Requires the dblens-postgres container to be running (docker-compose up postgres).
/// Skipped automatically when PostgreSQL is not reachable.
/// Run with: dotnet test --filter "Category=Integration"
/// </summary>
public sealed class PostgresTableDetailsTests(PostgresFixture fixture) : TableDetailsTestsBase(fixture), IClassFixture<PostgresFixture>
{
    private readonly PostgresFixture _fixture = fixture;

    private bool ShouldSkip => !_fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_EmailColumn_IsTextNotNullable()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var email = result.Tables[0].Columns.Single(c => c.Name == "email");
        email.DataType.Should().Be("text");
        email.IsNullable.Should().BeFalse();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_ForeignKeyOnDelete_IsPopulated()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // orders has a FK to users with ON DELETE NO ACTION (default)
        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["orders"]));

        var fkToUsers = result.Tables[0].ForeignKeysOutgoing
            .Single(fk => fk.ToTable == "users");

        fkToUsers.OnDelete.Should().NotBeNullOrEmpty();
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
        // categories.parent_id → categories.id
        t.ForeignKeysOutgoing.Should().ContainSingle(fk =>
            fk.ToTable == "categories" && fk.FromSchema == "public");
        t.ForeignKeysIncoming.Should().ContainSingle(fk =>
            fk.FromTable == "categories");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_MultipleTables_AreAllReturned()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users", "orders"]));

        result.Tables.Should().HaveCount(2);
        result.Tables.Select(t => t.Name).Should().Contain(["users", "orders"]);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Columns_AreSortedByOrdinalPosition()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var positions = result.Tables[0].Columns.Select(c => c.OrdinalPosition).ToList();
        positions.Should().BeInAscendingOrder();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Indexes_AreSortedAlphabetically()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables[0].Indexes.Select(i => i.Name).Should().BeInAscendingOrder();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_IndexDefinition_ContainsCreateIndex()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables[0].Indexes
            .Should().OnlyContain(i => i.Definition.StartsWith("CREATE", StringComparison.OrdinalIgnoreCase));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Products_HasNumericPriceColumn()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["products"]));

        var price = result.Tables[0].Columns.Single(c => c.Name == "price");
        price.DataType.Should().Contain("numeric");
        price.NumericPrecision.Should().Be(10);
        price.NumericScale.Should().Be(2);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_UniqueEmailConstraint_ExistsAsIndex()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        // email TEXT NOT NULL UNIQUE — creates a unique index
        var result = await _fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables[0].Indexes.Should().Contain(i => i.IsUnique && i.Columns.Contains("email"));
    }
}
