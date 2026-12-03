using System.Text;
using System.Text.Json;
using FluentAssertions;
using ModelContextProtocol.Protocol;

namespace DbLens.Tests;

/// <summary>
/// What a model reads: <c>tools/list</c> and the answer of each tool on the demo, in bytes. Not a check of behaviour: it rewrites
/// <c>docs/roadmap/token-baseline.md</c>, so it runs only when <c>DBLENS_MEASURE=1</c> is set
/// (<c>DBLENS_MEASURE=1 dotnet test --filter Category=Measure</c>), and CI leaves it out (<c>Category!=Measure</c>). Tokens are bytes / 4, an estimate.
/// </summary>
public sealed class TokenBaselineMeasure
{
    private const string Start = "<!-- measure:start -->";
    private const string End = "<!-- measure:end -->";

    private static readonly Dictionary<string, object?> Users = new() { ["tables"] = new[] { "users" } };

    private static string Root()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "dblens.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("dblens.slnx not found above the test output.");
    }

    private static IEnumerable<(string Tool, Dictionary<string, object?> Arguments)> Calls(string root) =>
    [
        ("ping", []),
        ("get_schema", []),
        ("get_table_details", Users),
        ("analyze_indexes", new() { ["schema"] = "public" }),
        ("analyze_fragmentation", new() { ["schema"] = "public" }),
        ("analyze_denormalization", new() { ["schema"] = "public" }),
        ("analyze_table_hygiene", new() { ["schema"] = "public" }),
        ("build_glossary", new() { ["schema"] = "public" }),
        ("check_cascade_paths", []),
        ("check_migration_safety", new() { ["ddl"] = "ALTER TABLE public.users ADD COLUMN nickname text NOT NULL DEFAULT '';" }),
        ("compare_ef_model", new() { ["snapshotPath"] = Path.Combine(root, "samples", "DemoShop.EfCore", "Migrations", "PostgreSql", "ShopPostgresContextModelSnapshot.cs") }),
        ("explain_query", new() { ["sql"] = "SELECT id, email FROM public.users WHERE id = 1" }),
        ("find_hot_queries", []),
        ("infer_relationships", new() { ["schema"] = "public" }),
        ("scan_gdpr", new() { ["schema"] = "public" }),
        ("certify_query", new() { ["name"] = "measure_users", ["question"] = "How many users are there?", ["sql"] = "SELECT count(*) FROM public.users" }),
        ("list_certified_queries", []),
        ("query_with_receipt", new() { ["sql"] = "SELECT count(*) FROM public.users" }),
    ];

    /// <summary>The bytes of the fields that are <c>null</c>: the name, the colon and the value, and the comma that went with it.</summary>
    private static int NullBytes(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Sum(p => p.Value.ValueKind == JsonValueKind.Null ? Encoding.UTF8.GetByteCount(p.Name) + 2 + 1 + 4 + 1 : NullBytes(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Sum(NullBytes),
        _ => 0,
    };

    [SkippableFact]
    [Trait("Category", "Measure")]
    public async Task WriteTheBaseline()
    {
        Skip.If(Environment.GetEnvironmentVariable("DBLENS_MEASURE") != "1", "Set DBLENS_MEASURE=1 to measure and rewrite docs/roadmap/token-baseline.md.");
        Skip.If(!await TestConnections.IsReachableAsync(Core.Models.DatabaseDialect.PostgreSql), TestSkip.Reason);
        var root = Root();
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:PostgreSql"] = TestConnections.PostgreSql,
            ["DbLens:AllowQueryResults"] = "true",
        };
        await using var mcp = await McpHarness.StartAsync(settings);

        var tools = await mcp.Client.ListToolsAsync();
        var listed = tools.Select(t => (t.Name, Description: Encoding.UTF8.GetByteCount(t.Description ?? ""), Schema: Encoding.UTF8.GetByteCount(t.ProtocolTool.InputSchema.GetRawText()))).OrderBy(t => t.Name, StringComparer.Ordinal).ToList();

        List<(string Tool, bool Error, int Text, int Null, int Target, bool Structured)> answers = [];
        foreach (var (tool, arguments) in Calls(root))
        {
            var result = await mcp.Client.CallToolAsync(tool, arguments);
            var text = string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text));
            var error = result.IsError == true;
            var json = error ? default : JsonDocument.Parse(text).RootElement;
            var target = !error && json.ValueKind == JsonValueKind.Object && json.TryGetProperty("target", out var t) ? Encoding.UTF8.GetByteCount(t.GetRawText()) : 0;
            answers.Add((tool, error, Encoding.UTF8.GetByteCount(text), error ? 0 : NullBytes(json), target, result.StructuredContent is not null));
        }

        var markdown = new StringBuilder();
        var structured = answers.Count(a => a.Structured);
        markdown.AppendLine(structured > 0
            ? $"**{structured} of {answers.Count} answers carry `structuredContent` besides the text: the JSON travels twice.**"
            : "No answer carries `structuredContent`: the JSON travels once, as text.");
        markdown.AppendLine();
        markdown.AppendLine("## tools/list");
        markdown.AppendLine();
        markdown.AppendLine("| Tool | Description (bytes) | Parameter schema (bytes) |");
        markdown.AppendLine("|---|---:|---:|");
        foreach (var (name, description, schema) in listed) markdown.AppendLine($"| `{name}` | {description} | {schema} |");
        markdown.AppendLine($"| **{listed.Count} tools** | **{listed.Sum(t => t.Description)}** | **{listed.Sum(t => t.Schema)}** |");
        markdown.AppendLine();
        var total = listed.Sum(t => t.Description + t.Schema);
        markdown.AppendLine($"Total {total} bytes, about {total / 4} tokens, every session.");
        markdown.AppendLine();
        markdown.AppendLine("## Answers, default parameters on the demo");
        markdown.AppendLine();
        markdown.AppendLine("| Tool | Bytes | ~Tokens | `null` fields (bytes) | `null` share | `target` (bytes) |");
        markdown.AppendLine("|---|---:|---:|---:|---:|---:|");
        foreach (var a in answers)
            markdown.AppendLine($"| `{a.Tool}`{(a.Error ? " (error)" : "")} | {a.Text} | {a.Text / 4} | {a.Null} | {(a.Text == 0 ? 0 : 100.0 * a.Null / a.Text):F1}% | {a.Target} |");
        var bytes = answers.Sum(a => a.Text);
        markdown.AppendLine($"| **all** | **{bytes}** | **{bytes / 4}** | **{answers.Sum(a => a.Null)}** | **{(bytes == 0 ? 0 : 100.0 * answers.Sum(a => a.Null) / bytes):F1}%** | **{answers.Sum(a => a.Target)}** |");

        var path = Path.Combine(root, "docs", "roadmap", "token-baseline.md");
        var generated = $"{Start}\n{markdown}{End}\n";
        var existing = File.Exists(path) ? File.ReadAllText(path) : "# Token baseline\n\n";
        var from = existing.IndexOf(Start, StringComparison.Ordinal);
        var to = existing.IndexOf(End, StringComparison.Ordinal);
        File.WriteAllText(path, from >= 0 && to > from ? existing[..from] + generated + existing[(to + End.Length + 1)..] : existing.TrimEnd() + "\n\n" + generated);
        answers.Where(a => a.Error).Select(a => a.Tool).Should().BeEmpty("every call of the measure must be one that works on the demo");
    }
}
