using DbLens.Core.Models;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>The schema overview on the demo, the same on both engines: what is the same is here, what the engines do differently is asserted in the derived class.</summary>
public abstract class SchemaOverviewTestsBase(IDatabaseFixture fixture)
{
    private bool ShouldSkip => !fixture.IsReachable;

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_DefaultRequest_ReturnsAtLeastEightTables()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest());

        var userSchema = result.Schemas.Single(s => s.Name == fixture.UserSchema);
        userSchema.TableCount.Should().BeGreaterThanOrEqualTo(8);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_UsersTable_HasApproximateRowCountInExpectedRange()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest(SchemaFilter: fixture.UserSchema));

        var users = result.Schemas
            .SelectMany(s => s.Objects)
            .Single(o => o.Name == "users");

        // 20 rows seeded; the count is the engine's own estimate
        users.ApproximateRowCount.Should().NotBeNull();
        users.ApproximateRowCount.Should().BeInRange(15, 25);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_CategoriesTable_HasOneOutgoingForeignKey()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest(SchemaFilter: fixture.UserSchema));

        var categories = result.Schemas
            .SelectMany(s => s.Objects)
            .Single(o => o.Name == "categories");

        // self-referencing FK: parent_id -> id
        categories.OutgoingForeignKeys.Should().Be(1);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_AllPopulatedTables_HavePositiveTotalSizeBytes()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest(SchemaFilter: fixture.UserSchema));

        var tables = result.Schemas
            .SelectMany(s => s.Objects)
            .Where(o => o.Kind == DatabaseObjectKind.Table);

        tables.Should().OnlyContain(o => o.TotalSizeBytes > 0);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_NamePatternFilter_ReturnsOnlyMatchingObjects()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(
            new SchemaOverviewRequest(NamePattern: "order%"));

        var names = result.Schemas.SelectMany(s => s.Objects).Select(o => o.Name).ToList();
        names.Should().NotBeEmpty();
        names.Should().OnlyContain(n => n.StartsWith("order"));
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_NamePatternOrder_ReturnsTwoResults()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(
            new SchemaOverviewRequest(SchemaFilter: fixture.UserSchema, NamePattern: "order%"));

        result.Schemas.SelectMany(s => s.Objects).Should().HaveCount(2);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_SchemasAndObjects_AreSortedAlphabetically()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest());

        result.Schemas.Select(s => s.Name).Should().BeInAscendingOrder();
        foreach (var schema in result.Schemas)
            schema.Objects.Select(o => o.Name).Should().BeInAscendingOrder();
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_AllObjects_HaveTotalSizeHuman()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest());

        result.Schemas.SelectMany(s => s.Objects)
            .Should().OnlyContain(o => !string.IsNullOrEmpty(o.TotalSizeHuman));
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_UsersTable_HasAtLeastThreeIncomingForeignKeys()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest(SchemaFilter: fixture.UserSchema));

        var users = result.Schemas
            .SelectMany(s => s.Objects)
            .Single(o => o.Name == "users" && o.Kind == DatabaseObjectKind.Table);

        // addresses (CASCADE), orders (CASCADE), audit_logs (SET NULL) all have FKs pointing to users
        users.IncomingForeignKeys.Should().BeGreaterThanOrEqualTo(3);
    }

    [SkippableFact]

    [Trait("Category", "Integration")]
    public async Task GetSchemaOverview_SummaryAndMetadata_AreCorrect()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetSchemaOverviewAsync(new SchemaOverviewRequest());

        result.Summary.Should().NotBeNullOrWhiteSpace();
        result.Dialect.Should().Be(fixture.Inspector!.Dialect.ToString());
        result.Database.Should().Be("dblens_demo");
        result.GeneratedAt.Should().NotBeNullOrWhiteSpace();
    }
}
