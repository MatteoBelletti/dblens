using FluentAssertions;
using ModelContextProtocol.Protocol;

namespace DbLens.Tests;

/// <summary>What <c>tools/list</c> offers: a tool the operator has not enabled is not in it.</summary>
public sealed class ToolListingTests
{
    private static async Task<string[]> ListedAsync(McpHarness mcp) =>
        [.. (await mcp.Client.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task QueryWithReceipt_IsListedOnlyWhenTheOperatorEnablesQueryResults_AndNothingElseChanges()
    {
        await using var byDefault = await McpHarness.StartAsync(new Dictionary<string, string?>());
        await using var enabled = await McpHarness.StartAsync(new Dictionary<string, string?> { ["DbLens:AllowQueryResults"] = "true" });

        var off = await ListedAsync(byDefault);
        var on = await ListedAsync(enabled);

        off.Should().NotContain("query_with_receipt").And.Contain(["certify_query", "list_certified_queries", "ping", "explain_query"]);
        on.Should().Equal([.. off.Append("query_with_receipt").Order(StringComparer.Ordinal)]);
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
