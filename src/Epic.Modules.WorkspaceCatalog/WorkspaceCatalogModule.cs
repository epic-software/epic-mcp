using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Modules.WorkspaceCatalog;

/// <summary>
/// Selects the published catalog projection independently of Workspace setup and model editing.
/// </summary>
public sealed class WorkspaceCatalogModule : IMcpModule
{
    /// <summary>
    /// Keeps selection and runtime identity tied to this module.
    /// </summary>
    public const string ModuleId = "workspace-catalog";

    /// <inheritdoc/>
    public string Id => ModuleId;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [new("tool", "workspace_catalog")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [new("workspace-catalog.read", "workspace_catalog")];
    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) { }
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<WorkspaceCatalogTools>();
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
