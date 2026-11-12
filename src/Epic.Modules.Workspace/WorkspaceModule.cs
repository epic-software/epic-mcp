using Epic.Workspace;
using Epic.Workspace.Data.Sql;
using Epic.Connectors.Ado.Settings;
using Epic.Connectors.Ado.Work;
using Epic.Infra.Sqlite;
using Epic.Reviews.Contracts.WorkItems;
using Epic.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Epic.Workspace.Persistence;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Owns Workspace tools and lifecycle and selects storage and provider implementations.
/// </summary>
public sealed class WorkspaceModule : IMcpModule, IMcpAppHost
{
    private const string ToolSelectionInstructions =
        "For requests to open, init, initialize, create or start an Epic workspace, call create_workspace. " +
        "For requests to open, read, show or inspect a work item or workitem, call " + WorkItemTools.ReadName + ". " +
        "workspace_open is reserved for the application to resume an existing workspace. " +
        "Follow the selected tool's prerequisites. Report generation and storage use separate calls. Save reports only when the user requests it.";

    /// <inheritdoc/>
    public string Id => "workspace";
    /// <summary>
    /// Keeps the app resource URI stable across module versions.
    /// </summary>
    public const string AppUri = "ui://epic/workspace/app.html";

    /// <inheritdoc/>
    public string AppResourceUri => AppUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..SettingsTools.Features,
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)),
        new("tool", RepositoryChangesTools.ListName), new("tool", RepositoryChangesTools.PatchName), new("tool", RepositoryChangesTools.CommitsName),
        new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new("workspace.read", "workspace_open"), new("workspace.write", "workspace_launch")];

    /// <inheritdoc/>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddWorkspacePersistence(EpicDatabase.ResolvePath());
        services.Configure<McpServerOptions>(options => options.ServerInstructions = string.Join("\r\n",
            new[] { options.ServerInstructions, ToolSelectionInstructions }.Where(instruction => !string.IsNullOrWhiteSpace(instruction))));
        services.AddSingleton<ConfigurationCatalog>();
        services.AddSingleton<WorkItemReports>();
        services.AddSingleton<WorkspaceRegistration>();
        services.AddSingleton<IRepositoryDiffReader, GitRepositoryDiffReader>();
        services.AddSingleton<RepositoryChanges>();
        services.TryAddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(EpicDatabase.ResolvePath()));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        services.AddSingleton<IConfigurationOwner>(provider => new AdoSettingsPageService(provider.GetRequiredService<IAdoSettingsService>(), ReadAdoToken));
        services.TryAddSingleton<IWorkItemReportService>(provider => new AdoWorkItemReportService(async token => (await provider.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(token)).AzureDevOpsOrganizationUrl, ReadAdoToken));
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        SettingsTools.Register(server, AppUri);
        server.WithTools<WorkspaceTools>().WithTools<WorkItemTools>().WithTools<RepositoryChangesTools>()
            .WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();
    }

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await SqliteSettingsSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        await services.GetRequiredService<ConfigurationCatalog>().InitializeAsync(cancellationToken);
        await WorkspacePersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
    }

    /// <summary>
    /// Reads the credential at call time so settings and reports use one policy.
    /// </summary>
    internal static string? ReadAdoToken() => Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
}
