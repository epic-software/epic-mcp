using System.Text.Json;
using ModelContextProtocol.Protocol;
using TUnit.Core.Interfaces;

namespace Epic.Process.Tests;

public sealed class ApplicationHost : IAsyncInitializer, IAsyncDisposable
{
    internal ServerProcess Server { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
            """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
        Server = await ServerProcess.StartAsync("workspace,workspace-catalog,reviews,index,designer",
            extra: new() { ["MCP_DEFAULT_MODULE"] = "designer" }, capabilities: capabilities, seedCatalog: true);
    }

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}
