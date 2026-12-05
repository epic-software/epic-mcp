using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Applies the checks every tool call passes before a module's tool runs.
/// </summary>
/// <remarks>
/// Two rules hold for every module. A tool declared for the app view alone is neither listed to nor callable by
/// a client that did not declare MCP Apps support, because such a client hands every listed tool to the model.
/// The filter reports missing or unknown arguments and incompatible JSON types when it can identify them
/// before binding. These calls do not run the tool or consume an operation permit.
/// </remarks>
public static class ToolBoundary
{
    /// <summary>
    /// Registers the list and call filters on the host's server builder.
    /// </summary>
    /// <param name="server">Host-owned SDK builder; modules may register their tools before or after this call.</param>
    /// <returns>The builder provided in <paramref name="server"/>.</returns>
    public static IMcpServerBuilder WithToolBoundary(this IMcpServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return server.WithRequestFilters(filters =>
        {
            filters.AddListToolsFilter(next => async (context, cancellationToken) =>
            {
                ListToolsResult result = await next(context, cancellationToken).ConfigureAwait(false);
                if (!McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
                {
                    result.Tools = [.. result.Tools.Where(tool => !AppToolVisibility.IsAppOnly(tool))];
                }

                return result;
            });
            filters.AddCallToolFilter(next => (context, cancellationToken) =>
                Refuse(context) is { } refusal ? ValueTask.FromResult(refusal) : next(context, cancellationToken));
        });
    }

    // Returns the refusal for a call that must not reach its tool, or null when the call may proceed.
    private static CallToolResult? Refuse(RequestContext<CallToolRequestParams> context)
    {
        Tool? tool = (context.MatchedPrimitive as McpServerTool)?.ProtocolTool;
        if (tool is null && context.Params?.Name is { } name
            && context.Server.ServerOptions.ToolCollection is { } tools && tools.TryGetPrimitive(name, out McpServerTool? registered))
        {
            tool = registered.ProtocolTool;
        }

        if (tool is null)
        {
            // The SDK answers an unknown tool with its own protocol error.
            return null;
        }

        if (AppToolVisibility.IsAppOnly(tool) && !McpAppDisplay.IsAvailable(context.Server.ClientCapabilities))
        {
            return Rejected(tool, $"'{tool.Name}' is available only inside the Epic app view. " +
                "This client did not declare MCP Apps support, so the tool is not offered here.");
        }

        IReadOnlyList<string> problems = ToolArguments.Validate(tool.InputSchema, context.Params?.Arguments);
        return problems.Count == 0
            ? null
            : Rejected(tool, $"Invalid arguments for '{tool.Name}'. {string.Join(" ", problems)} Correct the arguments and call the tool again.");
    }

    // A tool that declares an output schema promises that shape for any structured content, so its refusal carries text alone.
    private static CallToolResult Rejected(Tool tool, string message) =>
        tool.OutputSchema is null ? ToolResults.Rejected(message) : ToolResults.Error(message);
}
