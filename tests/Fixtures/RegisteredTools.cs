using System.Text.Json;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Testing;

/// <summary>
/// Calls the registered MCP tool contract without accessing private handler types.
/// </summary>
internal static class RegisteredTools
{
    /// <summary>
    /// Supplies caller-owned JSON arguments and a real request context to the production registration.
    /// </summary>
    internal static async Task<CallToolResult> InvokeAsync(IMcpModule module,
        Action<IServiceCollection> configure, string name, object arguments, CancellationToken cancellationToken)
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        module.ConfigureMcp(registrations.AddMcpServer());
        configure(registrations);
        await using ServiceProvider services = registrations.BuildServiceProvider();
        McpServerOptions options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;
        await using var server = McpServer.Create(new StreamServerTransport(Stream.Null, Stream.Null, "test"), options,
            serviceProvider: services);
        var parameters = new CallToolRequestParams
        {
            Name = name,
            Arguments = JsonSerializer.SerializeToElement(arguments, ModuleContract.Json).EnumerateObject()
                .ToDictionary(property => property.Name, property => property.Value)
        };
        var request = new RequestContext<CallToolRequestParams>(server,
            new JsonRpcRequest { Id = new RequestId(1), Method = "tools/call" }, parameters)
        {
            Services = services
        };
        McpServerTool tool = options.ToolCollection!.Single(candidate => candidate.ProtocolTool.Name == name);
        return await tool.InvokeAsync(request, cancellationToken);
    }
}
