using System.Text.Json.Nodes;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp;

/// <summary>
/// Reads which callers a tool declares itself for under the MCP Apps extension.
/// </summary>
/// <remarks>
/// A host that implements MCP Apps keeps a tool without model visibility away from the model. A client that does
/// not implement the extension ignores the declaration, so the server has to apply it for that client.
/// </remarks>
public static class AppToolVisibility
{
    /// <summary>
    /// Reports whether a tool is declared for the app view alone.
    /// </summary>
    /// <param name="tool">The tool as the server lists it.</param>
    /// <returns>
    /// True when the tool's <c>_meta.ui.visibility</c> is a list without the model entry. A tool without the
    /// declaration is visible to the model and the app, as the extension specifies.
    /// </returns>
    public static bool IsAppOnly(Tool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.Meta?["ui"] is JsonObject ui && ui["visibility"] is JsonArray visibility
            && !visibility.Any(entry => entry is JsonValue value && value.TryGetValue(out string? audience)
                && audience == McpUiToolVisibility.Model);
    }
}
