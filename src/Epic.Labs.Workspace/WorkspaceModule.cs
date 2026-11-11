using Epic.Labs.Workspace.Definitions;
using Epic.Labs.Workspace.Persistence;
using Epic.Infra.Sql;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>Hosts the Domain workspace without a second web server.</summary>
public sealed class WorkspaceModule : IMcpModule, IMcpAppHost
{
    private const string ToolSelectionInstructions =
        "For requests to open, init, initialize, create or start an Epic workspace, call create_workspace. " +
        "For requests to open, read, show or inspect a work item or workitem, call " + WorkItemTools.ReadName + ". " +
        "workspace_open is reserved for the application to resume an existing workspace. " +
        "Follow the selected tool's prerequisites and dossier workflow.";

    /// <inheritdoc/>
    public string Id => "workspace";
    /// <summary>Gives the package a stable resource URI for its app tools.</summary>
    public const string AppUri = "ui://epic/workspace/app.html";

    /// <inheritdoc/>
    public string AppResourceUri => AppUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)),
        new("tool", RepositoryChangesTools.ListName), new("tool", RepositoryChangesTools.PatchName),
        new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("workspace.read", "workspace_model_get"), new("workspace.write", "workspace_context_create")];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        var path = EpicDatabase.ResolvePath();
        services.Configure<McpServerOptions>(options => options.ServerInstructions = string.Join("\r\n",
            new[] { options.ServerInstructions, ToolSelectionInstructions }.Where(instruction => !string.IsNullOrWhiteSpace(instruction))));
        services.AddWorkspacePersistence(path);
        services.AddSingleton<ICheckoutOriginReader, GitCheckoutOriginReader>();
        services.AddSingleton<WorkItemReports>();
        services.AddSingleton(new WorkspaceDatabasePath(path));
        services.AddSingleton<DefinitionService>();
        services.AddSingleton<WorkspaceRegistration>();
        services.AddSingleton<RepositoryPullRequests>();
        services.AddSingleton<IRepositoryDiffReader, GitRepositoryDiffReader>();
        services.AddSingleton<RepositoryChanges>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server) =>
        server.WithTools<WorkspaceTools>().WithTools<WorkItemTools>().WithTools<RepositoryChangesTools>()
            .WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        try
        {
            await EpicDatabaseMigrator.VerifyAsync(services.GetRequiredService<WorkspaceDatabasePath>().Value, EpicDatabaseFeature.Workspace, cancellationToken);
        }
        catch (EpicDatabaseSchemaException error)
        {
            services.GetService<ILogger<WorkspaceModule>>()?.LogError("{Recovery}", error.Message);
            throw;
        }
    }

    private sealed record WorkspaceDatabasePath(string Value);
}
