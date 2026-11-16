using System.Text.Json.Nodes;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Exposes a self-contained View with the same CSP on discovery and read.
/// </summary>
internal static class WorkspaceResource
{
    private static readonly Lazy<string> Html = new(() => WorkspaceAssets.Read("workspace.html"));

    /// <summary>
    /// Publishes the embedded HTML without requiring external resource or connection origins.
    /// </summary>
    internal static McpServerResource Create()
    {
        JsonObject? meta = null;
        var resource = McpServerResource.Create(() => new TextResourceContents
        {
            Uri = WorkspaceTools.Uri,
            MimeType = McpApps.HtmlMimeType,
            Text = Html.Value,
            Meta = (JsonObject?)meta?.DeepClone()
        }, new()
        {
            Name = "workspace_app",
            Title = "Epic workspace",
            UriTemplate = WorkspaceTools.Uri,
            Description = "Interactive Epic domain modeling workspace.",
            MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() });
        meta = (JsonObject?)resource.ProtocolResourceTemplate.Meta?.DeepClone() ?? new();
        meta["openai/ui"] = new JsonObject
        {
            ["availableDisplayModes"] = new JsonArray("inline", "fullscreen"),
            ["preferredDisplayMode"] = "fullscreen"
        };
        return resource;
    }

    /// <summary>
    /// Lets diagram views request the pinned renderer only when needed.
    /// </summary>
    internal static McpServerResource CreateDiagramRenderer() =>
        McpServerResource.Create(() => Renderer.Value, new()
        {
            Name = "workspace_diagram_renderer",
            UriTemplate = "epic://workspace/mermaid.js",
            Description = "Mermaid renderer for Workspace diagrams.",
            MimeType = "text/javascript"
        });

    private static readonly Lazy<string> Renderer = new(() => WorkspaceAssets.Read("mermaid.js"));
}
