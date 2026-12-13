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
    public IReadOnlyCollection<McpFeature> Features => [new("tool", WorkspaceCatalogTools.ToolName)];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [new(WorkspaceCatalogActions.Read, WorkspaceCatalogTools.ToolName)];
    /// <summary>
    /// Tells a model where the identifiers other tools ask for come from.
    /// </summary>
    private const string Instructions =
        "Find workspace IDs, repository IDs and repository short keys with " + WorkspaceCatalogTools.ToolName + ". Never invent an ID.";

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services) => services.AddServerInstructions(Instructions);
    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<WorkspaceCatalogTools>();
    /// <inheritdoc/>
    public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
