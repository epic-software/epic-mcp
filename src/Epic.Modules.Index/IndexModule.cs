using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Owns the Index module's metadata and lifecycle and selects its storage implementation.
/// </summary>
public sealed class IndexModule : IMcpModule
{
    /// <summary>
    /// Keeps selection and runtime identity tied to this module.
    /// </summary>
    public const string ModuleId = "index";

    /// <inheritdoc/>
    public string Id => ModuleId;

    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features =>
        [.. IndexToolSurface.Features, new("resource", IndexAssets.PageName), new("resource", IndexAssets.DiagramRendererName)];

    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities =>
        [new(IndexActions.Read, IndexTools.CatalogName), new(IndexActions.Write, IndexTools.UploadName)];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddIndexDataSql(EpicDatabase.ResolvePath());
        services.AddSingleton<IndexCatalogs>();
        services.AddSingleton<IndexDocuments>();
        services.AddSingleton<IndexSummaries>();
        services.AddSingleton<IndexDossiers>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        IndexToolSurface.Register(server);
        server.WithResources(IndexAssets.CreateResources()).WithMcpApps();
    }

    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        IndexSqlRegistration.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<IndexModule>>());
}
