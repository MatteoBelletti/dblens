using FluentAssertions;
using ModelContextProtocol.Protocol;

namespace DbLens.Tests;

/// <summary>What <c>tools/list</c> offers: a tool the operator has not enabled is not in it.</summary>
public sealed class ToolListingTests
{
    private static async Task<string[]> ListedAsync(McpHarness mcp) =>
        [.. (await mcp.Client.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task ByDefault_QueryWithReceiptIsNotListed_AndTheOtherSeventeenAre()
    {
        await using var mcp = await McpHarness.StartAsync(new Dictionary<string, string?>());

        var listed = await ListedAsync(mcp);

        listed.Should().NotContain("query_with_receipt");
        listed.Should().HaveCount(17).And.Contain(["certify_query", "list_certified_queries", "ping", "explain_query"]);
    }

    [Fact]
    public async Task WhenTheOperatorEnablesQueryResults_TheToolIsListed()
    {
        await using var mcp = await McpHarness.StartAsync(new Dictionary<string, string?> { ["DbLens:AllowQueryResults"] = "true" });

        (await ListedAsync(mcp)).Should().HaveCount(18).And.Contain("query_with_receipt");
    }

    [SkippableFact]
    [Trait("Category", "Integration")]
    public async Task WhenEnabled_TheToolAnswersAsBefore()
    {
        Skip.If(!await TestConnections.IsReachableAsync(Core.Models.DatabaseDialect.PostgreSql), TestSkip.Reason);
        await using var mcp = await McpHarness.StartAsync(new Dictionary<string, string?>
        {
            ["DbLens:AllowQueryResults"] = "true",
            ["ConnectionStrings:PostgreSql"] = TestConnections.PostgreSql,
        });

        var result = await mcp.Client.CallToolAsync("query_with_receipt", new Dictionary<string, object?> { ["sql"] = "SELECT count(*) AS n FROM public.users" });

        result.IsError.Should().NotBe(true);
        string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text)).Should().Contain("\"n\"");
    }
}
