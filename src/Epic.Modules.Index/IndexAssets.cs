using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Packages the reader with the module that serves its MCP resources.
/// </summary>
internal static class IndexAssets
{
    /// <summary>
    /// Gives the reader resource one stable discovery name.
    /// </summary>
    internal const string PageName = "index_app";

    /// <summary>
    /// Lets the app launcher identify the reader without opening another resource.
    /// </summary>
    internal const string AppUri = "ui://epic/index/app.html";

    /// <summary>
    /// Keeps the diagram renderer separate from the initial reader payload.
    /// </summary>
    internal const string DiagramRendererName = "index_diagram_renderer";

    private const string DiagramRendererUri = "epic://index/mermaid.js";
    private static readonly Lazy<string> DiagramRenderer = new(() => ReadAsset("mermaid.js"));

    /// <summary>
    /// Serves the same embedded assets through the module's MCP connection.
    /// </summary>
    internal static McpServerResource[] CreateResources() => [CreatePage(), CreateDiagramRenderer()];

    private static McpServerResource CreatePage()
    {
        var html = new Lazy<string>(() => ReadAsset("index.html"));
        var resource = McpServerResource.Create(() => html.Value, new()
        {
            Name = PageName,
            Title = "Epic Index",
            UriTemplate = AppUri,
            Description = "Browse, read, and upload Markdown in an Epic workspace index.",
            MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() });
        return resource;
    }

    private static McpServerResource CreateDiagramRenderer() =>
        McpServerResource.Create(() => DiagramRenderer.Value, new()
        {
            Name = DiagramRendererName,
            UriTemplate = DiagramRendererUri,
            Description = "Mermaid renderer for Index Markdown.",
            MimeType = "text/javascript"
        });

    private static string ReadAsset(string name)
    {
        using Stream stream = typeof(IndexAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The Index asset '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
