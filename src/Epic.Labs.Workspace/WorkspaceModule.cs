using Epic.Labs.Workspace.Definitions;
using Epic.Labs.Workspace.Persistence;
using Epic.Infra.Sql;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;

namespace Epic.Labs.Workspace;

/// <summary>Hosts the Domain workspace without a second web server.</summary>
public sealed class WorkspaceModule : IMcpModule
{
    /// <inheritdoc/>
    public string Id => "workspace";
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)), new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("workspace.read", "workspace_model_get"), new("workspace.write", "workspace_context_create")];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var path = EpicDatabase.ResolvePath();
        services.AddWorkspacePersistence(path);
        services.AddSingleton(new WorkspaceDatabasePath(path));
        services.AddSingleton<DefinitionService>();
        services.AddSingleton<WorkspaceRegistration>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<WorkspaceTools>().WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<WorkspaceDatabasePath>().Value, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<WorkspaceModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private sealed record WorkspaceDatabasePath(string Value);
}
