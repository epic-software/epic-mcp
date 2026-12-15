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
        // The host's Git reads ignore the runner's global and system Git config, so exact patch fixtures match on every machine.
        Directory.CreateDirectory(PreparedPackages.WorkRoot);
        string gitConfig = Path.Combine(PreparedPackages.WorkRoot, Guid.NewGuid() + ".gitconfig");
        await File.WriteAllTextAsync(gitConfig, "");
        Server = await ServerProcess.StartAsync("workspace,workspace-catalog,reviews,index,designer,backlog", extra: new()
        {
            ["MCP_DEFAULT_MODULE"] = "designer",
            ["GIT_CONFIG_GLOBAL"] = gitConfig,
            ["GIT_CONFIG_NOSYSTEM"] = "1"
        }, capabilities: capabilities, seedCatalog: true);
    }

    public ValueTask DisposeAsync() => Server.DisposeAsync();
}
