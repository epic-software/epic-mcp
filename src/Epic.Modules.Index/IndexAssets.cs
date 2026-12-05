using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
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
    /// Lets the app launcher identify the reader without opening another resource. The version segment is the hash of
    /// the built reader, so a host drops its cached reader exactly when the reader changes.
    /// </summary>
    internal const string AppUri = "ui://epic/index/" + AppContentVersion.Value + "/app.html";

    // The reader URI carries the hash of the reader, so what a host cached under it never goes stale. A week outlasts
    // any session and still fits the 32-bit millisecond count some clients read the hint into.
    private static readonly TimeSpan s_pageLifetime = TimeSpan.FromDays(7);

    /// <summary>
    /// Serves the embedded reader through the module's MCP connection. The reader draws diagrams with the renderer that
    /// Workspace serves, which is part of every composition.
    /// </summary>
    /// <returns>The reader resource. Its read result is the same for every user and stays fresh for a week.</returns>
    internal static McpServerResource[] CreateResources() => [CreatePage()];

    private static McpServerResource CreatePage()
    {
        var html = new Lazy<string>(() => ReadAsset("index.html"));
        var resource = McpServerResource.Create(() => new ReadResourceResult
        {
            Contents = [new TextResourceContents { Uri = AppUri, MimeType = McpApps.HtmlMimeType, Text = html.Value }],
            TimeToLive = s_pageLifetime,
            CacheScope = CacheScope.Public
        }, new()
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

    private static string ReadAsset(string name)
    {
        using Stream stream = typeof(IndexAssets).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The Index asset '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
