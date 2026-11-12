using Epic.Labs.Index.Contracts.Dossiers;
using Epic.Infra.Sql;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Supplies the Index app and its workspace-scoped document operations.
/// </summary>
public sealed class IndexModule : IMcpModule
{
    private const string PageName = "index_app";
    private const string DiagramRendererUri = "epic://index/mermaid.js";
    private static readonly Lazy<string> DiagramRenderer = new(() => ReadAsset("mermaid.js"));

    /// <summary>
    /// Names the UI resource used by the explicit Index app launcher.
    /// </summary>
    internal const string AppUri = "ui://epic/index/app.html";

    /// <inheritdoc/>
    public string Id => "index";

    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features =>
        [.. IndexToolSurface.Features, new("resource", PageName), new("resource", "index_diagram_renderer")];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new(WorkItemDossierHandoff.CatalogAction, IndexTools.CatalogName), new(WorkItemDossierHandoff.SaveAction, IndexTools.SaveWorkItemDossierName)];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var database = EpicDatabase.ResolvePath();
        services.AddWorkspaceCatalog(database);
        services.AddSingleton<IIndexStore>(new IndexStore(database));
        services.AddSingleton<IndexDocuments>();
        services.AddSingleton(new IndexDatabasePath(database));
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        IndexToolSurface.Register(server);
        server.WithResources([CreatePage(), CreateDiagramRenderer()]).WithMcpApps();
    }

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<IndexDatabasePath>().Value, EpicDatabaseFeature.Index, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<IndexModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private sealed record IndexDatabasePath(string Value);

    private static McpServerResource CreatePage()
    {
        var html = new Lazy<string>(() => ReadAsset("index.html"));
        var resource = McpServerResource.Create(() => html.Value, new()
        {
            Name = PageName, Title = "Epic Index", UriTemplate = AppUri,
            Description = "Browse, read, and upload Markdown in an Epic workspace index.", MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() });
        return resource;
    }

    private static McpServerResource CreateDiagramRenderer() =>
        McpServerResource.Create(() => DiagramRenderer.Value, new()
        {
            Name = "index_diagram_renderer", UriTemplate = DiagramRendererUri,
            Description = "Mermaid renderer for Index Markdown.", MimeType = "text/javascript"
        });

    private static string ReadAsset(string name)
    {
        using var stream = typeof(IndexModule).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The Index asset '{name}' is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
