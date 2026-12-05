using System.Text.Json.Nodes;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Exposes a self-contained View with the same CSP on discovery and read, and the one diagram renderer every Epic view loads.
/// </summary>
internal static class WorkspaceResource
{
    /// <summary>
    /// Names the one diagram renderer. Workspace is part of every composition, so the Workspace and Index views both read it here.
    /// </summary>
    internal const string DiagramRendererUri = "epic://workspace/mermaid.js";

    private const string RendererMimeType = "text/javascript";

    // The view URI carries the hash of the view, so what a host cached under it never goes stale. A week outlasts any
    // session and still fits the 32-bit millisecond count some clients read the hint into.
    private static readonly TimeSpan s_viewLifetime = TimeSpan.FromDays(7);

    // The renderer keeps one URI across releases because both views name it at build time. An hour spares a host the
    // megabytes on every open and bounds how long it can run the previous release's renderer after an upgrade.
    private static readonly TimeSpan s_rendererLifetime = TimeSpan.FromHours(1);

    private static readonly Lazy<string> s_html = new(() => WorkspaceAssets.Read("workspace.html"));
    private static readonly Lazy<string> s_renderer = new(() => WorkspaceAssets.Read("mermaid.js"));

    /// <summary>
    /// Publishes the embedded HTML without requiring external resource or connection origins, and lets a host cache it.
    /// </summary>
    /// <returns>The view resource. Its read result is the same for every user and stays fresh for a week.</returns>
    internal static McpServerResource Create()
    {
        JsonObject? meta = null;
        var resource = McpServerResource.Create(() => new ReadResourceResult
        {
            Contents =
            [
                new TextResourceContents
                {
                    Uri = WorkspaceTools.Uri,
                    MimeType = McpApps.HtmlMimeType,
                    Text = s_html.Value,
                    Meta = (JsonObject?)meta?.DeepClone()
                }
            ],
            TimeToLive = s_viewLifetime,
            CacheScope = CacheScope.Public
        }, new()
        {
            Name = "workspace_app",
            Title = "Epic",
            UriTemplate = WorkspaceTools.Uri,
            Description = "Open the enabled Epic app modules.",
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
    /// Lets diagram views request the pinned renderer only when needed, once for every module that draws diagrams.
    /// </summary>
    /// <returns>The renderer resource. Its read result is the same for every user and stays fresh for an hour.</returns>
    internal static McpServerResource CreateDiagramRenderer() =>
        McpServerResource.Create(() => new ReadResourceResult
        {
            Contents = [new TextResourceContents { Uri = DiagramRendererUri, MimeType = RendererMimeType, Text = s_renderer.Value }],
            TimeToLive = s_rendererLifetime,
            CacheScope = CacheScope.Public
        }, new()
        {
            Name = "workspace_diagram_renderer",
            UriTemplate = DiagramRendererUri,
            Description = "Mermaid renderer for diagrams in the Epic app views.",
            MimeType = RendererMimeType
        });
}
