using DbLens.Core.Models;
using FluentAssertions;

namespace DbLens.Tests;

/// <summary>The table details on the demo, the same on both engines: what is the same is here, what the engines do differently is asserted in the derived class.</summary>
public abstract class TableDetailsTestsBase(IDatabaseFixture fixture)
{
    private bool ShouldSkip => !fixture.IsReachable;

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_ReturnsTenColumns()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables.Should().ContainSingle();
        result.Tables[0].Columns.Should().HaveCount(10);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_IdColumn_IsIdentity()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var id = result.Tables[0].Columns.Single(c => c.Name == "id");
        id.IsIdentity.Should().BeTrue();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_HasPrimaryKey()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        var t = result.Tables[0];
        t.PrimaryKey.Should().NotBeNull();
        t.PrimaryKey!.Columns.Should().Equal("id");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_OutgoingForeignKeysIsEmpty()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables[0].ForeignKeysOutgoing.Should().BeEmpty();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_NonExistentTable_AppearsInNotFound()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users", "nonexistent_xyz"]));

        result.Tables.Should().ContainSingle();
        result.NotFound.Should().Contain("nonexistent_xyz");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_QualifiedAndUnqualifiedName_ReturnSameTable()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var r1 = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));
        var r2 = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest([$"{fixture.UserSchema}.users"]));

        r1.Tables[0].Columns.Count.Should().Be(r2.Tables[0].Columns.Count);
        r1.Tables[0].Indexes.Count.Should().Be(r2.Tables[0].Indexes.Count);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_MultipleTables_PreservesInputOrder()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["orders", "users"]));

        result.Tables[0].Name.Should().Be("orders");
        result.Tables[1].Name.Should().Be("users");
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_SummaryAndMetadata_AreCorrect()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Dialect.Should().Be(fixture.Inspector!.Dialect.ToString());
        result.Database.Should().Be("dblens_demo");
        result.GeneratedAt.Should().NotBeNullOrWhiteSpace();
        result.Summary.Should().Contain("1 of 1");
        result.Truncated.Should().BeFalse();
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_HasPrimaryKeyIndex()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        result.Tables[0].Indexes.Should().Contain(i => i.IsPrimary);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public async Task GetTableDetails_Users_HasAtLeastTwoIncomingForeignKeys()
    {
        Skip.If(ShouldSkip, TestSkip.Reason);

        var result = await fixture.Inspector!.GetTableDetailsAsync(
            new TableDetailsRequest(["users"]));

        // orders, addresses, and audit_logs (loose) reference users
        result.Tables[0].ForeignKeysIncoming.Should().HaveCountGreaterThanOrEqualTo(2);
    }
}
