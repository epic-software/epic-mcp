using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Workspace.Catalog.Data.Sql;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Selects the published catalog projection independently of Workspace setup and model editing.
/// </summary>
public sealed class WorkspaceCatalogModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "workspace-catalog";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [new("tool", "workspace_catalog")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [new("workspace-catalog.read", "workspace_catalog")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddWorkspaceCatalog(EpicDatabase.ResolvePath());
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<WorkspaceCatalogTools>();
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        SqliteWorkspaceCatalogSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken);
}
