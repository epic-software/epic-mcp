using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[Property("Requirement", "frontend-wire-payloads")]
[ParallelGroup("Published hosts")]
public sealed class WirePayloadTests
{
    [Test]
    [Arguments(true, "workspace-readable")]
    [Arguments(false, "workspace-refused")]
    public async Task EpicOpen_IndexLaunch_ProjectsTheWorkspaceAccessList(bool readable, string scenario, CancellationToken cancellationToken)
    {
        string actions = readable ? "workspace.read,index.read" : "index.read";
        await using ServerProcess host = await ServerProcess.StartAsync("index,designer", seedCatalog: true,
            extra: new() { ["MCP_ALLOWED_ACTIONS"] = actions });
        CallToolResult opened = await host.Client.CallToolAsync("epic_open", new Dictionary<string, object?> { ["module"] = "index" },
            cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("epic_open", scenario, opened, cancellationToken);

        CallToolResult catalog = await host.Client.CallToolAsync("index_catalog", cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("index_catalog", "seeded", catalog, cancellationToken);
        if (!readable)
        {
            return;
        }

        CallToolResult workspace = await host.Client.CallToolAsync("workspace_open", cancellationToken: cancellationToken);
        await WebPayload.MatchAsync("workspace_open", "seeded", workspace, cancellationToken);
    }
}
