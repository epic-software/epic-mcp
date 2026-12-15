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

    // The view of a connected installation declares the host of that installation, which its URI does not name: the URI
    // follows the content, and tool attributes name it at build time. So no cache may hand that read to the user of
    // another installation, and one that this installation keeps is used no longer than an hour after the host changes.
    private static readonly TimeSpan s_connectedViewLifetime = TimeSpan.FromHours(1);

    // The renderer keeps one URI across releases because both views name it at build time. An hour spares a host the
    // megabytes on every open and bounds how long it can run the previous release's renderer after an upgrade.
    private static readonly TimeSpan s_rendererLifetime = TimeSpan.FromHours(1);

    private static readonly Lazy<string> s_html = new(() => WorkspaceAssets.Read("epic.html"));
    private static readonly Lazy<string> s_renderer = new(() => WorkspaceAssets.Read("mermaid.js"));

    /// <summary>
    /// Publishes the embedded HTML without requiring external resource origins, and lets a host cache it.
    /// </summary>
    /// <param name="hostOrigin">
    /// The origin of the host that the view may send requests to itself, the only origin it may connect to, or
    /// <see langword="null"/> for a view that connects to nothing. An installation is connected to one host for as long
    /// as it runs, so the result stays the same while it runs.
    /// </param>
    /// <returns>
    /// The view resource. Without a host its read result is the same for every user and stays fresh for a week. With
    /// one it belongs to this installation: only the cache of its user may keep it, for an hour.
    /// </returns>
    internal static McpServerResource Create(string? hostOrigin = null)
    {
        bool connected = hostOrigin is not null;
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
            TimeToLive = connected ? s_connectedViewLifetime : s_viewLifetime,
            CacheScope = connected ? CacheScope.Private : CacheScope.Public
        }, new()
        {
            Name = "workspace_app",
            Title = "Epic",
            UriTemplate = WorkspaceTools.Uri,
            Description = "Open the enabled Epic app modules.",
            MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() { ConnectDomains = hostOrigin is null ? null : [hostOrigin] } });
        meta = (JsonObject?)resource.ProtocolResourceTemplate.Meta?.DeepClone() ?? new();
        meta["openai/ui"] = new JsonObject
        {
            ["availableDisplayModes"] = new JsonArray("inline", "fullscreen"),
            ["preferredDisplayMode"] = "fullscreen"
        };
        // The list names the view as a resource and not as a template, so it carries the same metadata as the read: a
        // client that takes the policy from the list gives the page the same addresses.
        if (resource.ProtocolResource is { } listed)
        {
            listed.Meta = (JsonObject)meta.DeepClone();
        }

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
