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
        new("tool", IndexTools.RequestSummaryName), new("tool", IndexTools.SummaryStatusName), new("tool", IndexTools.SaveSummaryName), new("resource", "index_app")];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("index.read", IndexTools.CatalogName), new("index.write", IndexTools.UploadName)];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var database = ResolvePath("EPIC_DATABASE",
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");
        var root = ResolvePath("EPIC_INDEX_UPLOAD_ROOT",
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Epic");
        services.AddSingleton(new IndexStore(database, new UploadStorage(root)));
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<IndexTools>().WithResources([CreatePage()]).WithMcpApps();

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        services.GetRequiredService<IndexStore>().Initialize(cancellationToken);
        return ValueTask.CompletedTask;
    }

    private static string ResolvePath(string variable, params string[] fallback)
    {
        var path = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine(fallback);
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"{variable} must be an absolute path.");
        return Path.GetFullPath(path);
    }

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
