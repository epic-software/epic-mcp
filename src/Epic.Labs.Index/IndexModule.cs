using Epic.Infra.Sql;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Supplies the Index page and its workspace-scoped upload operations.
/// </summary>
public sealed class IndexModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "index";

    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        new("tool", IndexTools.CatalogName), new("tool", IndexTools.CreateName),
        new("tool", IndexTools.FolderName), new("tool", IndexTools.UploadName), new("tool", IndexTools.ReadName),
        new("tool", IndexTools.SaveWorkItemDossierName),
        new("tool", IndexTools.RequestSummaryName), new("tool", IndexTools.ReadSummaryName), new("tool", IndexTools.SummaryStatusName), new("tool", IndexTools.SaveSummaryName), new("resource", "index_app")];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("index.read", IndexTools.CatalogName), new("index.write", IndexTools.UploadName)];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var database = EpicDatabase.ResolvePath();
        services.AddSingleton(new IndexStore(database));
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<IndexTools>().WithResources([CreatePage()]).WithMcpApps();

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
            Name = "index_app", Title = "Epic Index", UriTemplate = "ui://epic/index/app.html",
            Description = "Browse, read, and upload Markdown in an Epic workspace index.", MimeType = McpApps.HtmlMimeType
        });
        McpApps.SetResourceUi(resource, new() { Csp = new() });
        return resource;
    }
}
