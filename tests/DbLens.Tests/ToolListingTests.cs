using FluentAssertions;
using ModelContextProtocol.Protocol;

namespace DbLens.Tests;

/// <summary>What <c>tools/list</c> offers: a tool the operator has not enabled is not in it.</summary>
public sealed class ToolListingTests
{
    private static async Task<string[]> ListedAsync(McpHarness mcp) =>
        [.. (await mcp.Client.ListToolsAsync()).Select(t => t.Name).Order(StringComparer.Ordinal)];

    private static string[] Snapshot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "dblens.slnx"))) directory = directory.Parent;
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory!.FullName, "tests", "DbLens.Tests", "Fixtures", "tool-surface.json")));
        return [.. document.RootElement.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];
    }

    // The snapshot test builds its own server from the whole assembly, so this one ties what a client is served to it.
    [Fact]
    public async Task TheListedTools_AreTheContract_QueryWithReceiptAloneWaitsForTheOperator()
    {
        await using var byDefault = await McpHarness.StartAsync(new Dictionary<string, string?>());
        await using var enabled = await McpHarness.StartAsync(new Dictionary<string, string?> { ["DbLens:AllowQueryResults"] = "true" });

        (await ListedAsync(enabled)).Should().Equal(Snapshot());
        (await ListedAsync(byDefault)).Should().Equal(Snapshot().Where(name => name != "query_with_receipt"));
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
