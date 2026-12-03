using System.Reflection;
using DbLens.Mcp.Tools;
using ModelContextProtocol.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DbLens.Mcp.Infrastructure;

public static class DbLensServer
{
    /// <summary>The whole server but its transport: Program adds stdio or HTTP, the tests a pipe.</summary>
    public static IMcpServerBuilder AddDbLensServer(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(ServerPolicy.From(configuration));
        services.AddSingleton<IDatabaseInspectorFactory, DatabaseInspectorFactory>();
        services.AddSingleton(new CertifiedQueryStore(
            configuration["DbLens:CertifiedQueriesPath"] is { } path && ConfiguredDatabases.IsSet(path) ? path : CertifiedQueryStore.DefaultPath()));
        services.AddConfiguredDatabases(configuration);
        services.AddSingleton(new NamedConnections(configuration));

        // A tool the operator has not enabled is not listed: a model reads the description and the parameters of every tool in
        // every session, and would only be refused when it called this one. The tool still refuses a call made without the
        // setting (a host that builds it by hand), but through the server an unlisted tool is simply unknown.
        var policy = ServerPolicy.From(configuration);
        var tools = typeof(PingTool).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null && (policy.AllowQueryResults || t != typeof(QueryWithReceiptTool)));

        return services
            .AddMcpServer()
            .WithTools(tools)
            .WithRequestFilters(filters => filters.AddCallToolFilter(ToolErrors.Filter));
    }
}
