using Epic.Infra.Sql;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Supplies the Index page and its workspace-scoped upload operations.
/// </summary>
public sealed class IndexModule : IMcpModule, IMcpAppIntegration
{
    private const string PageName = "index_app";
    private string? appResourceUri;

    /// <inheritdoc/>
    public string Id => "index";

    /// <inheritdoc/>
    public string AppHostModuleId => "workspace";

    /// <inheritdoc/>
    public void AttachToApp(string resourceUri) => appResourceUri = resourceUri;

    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => appResourceUri is null
        ? [..IndexToolSurface.Features(appResourceUri)]
        : [..IndexToolSurface.Features(appResourceUri), new("resource", PageName)];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("index.read", IndexTools.CatalogName), new("index.write", IndexTools.SaveWorkItemDossierName)];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var database = EpicDatabase.ResolvePath();
        services.AddSingleton(new IndexStore(database));
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        IndexToolSurface.Register(server, appResourceUri);
        if (appResourceUri is not null)
            server.WithResources([CreatePage()]).WithMcpApps();
    }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        EpicDatabaseMigrator.VerifyAsync(EpicDatabase.ResolvePath(), cancellationToken);

    private static McpServerResource CreatePage()
    {
        var html = new Lazy<string>(() =>
        {
            using var stream = typeof(IndexModule).Assembly.GetManifestResourceStream("index.html")
                ?? throw new InvalidOperationException("The Index page is missing.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
        var resource = McpServerResource.Create(() => html.Value, new()
        {
            Name = PageName, Title = "Epic Index", UriTemplate = "ui://epic/index/app.html",
            Description = "Browse, read, and upload Markdown in an Epic workspace index.", MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() });
        return resource;
    }
}
