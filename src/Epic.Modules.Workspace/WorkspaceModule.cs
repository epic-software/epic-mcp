using Epic.Configuration;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Settings;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Providers;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Owns Workspace tools and lifecycle and selects storage and provider implementations.
/// </summary>
public sealed class WorkspaceModule : IMcpModule, IMcpAppHost
{
    private readonly EpicAppModules _appModules;

    /// <summary>
    /// Creates the Workspace module with its default standalone app configuration.
    /// </summary>
    public WorkspaceModule() : this([ModuleId], null)
    {
    }

    /// <summary>
    /// Creates the Workspace module with the host's visible app modules.
    /// </summary>
    public WorkspaceModule(string[] enabledAppModules, string? defaultAppModule)
    {
        _appModules = new(enabledAppModules, defaultAppModule);
    }

    private const string ToolSelectionInstructions =
        "For requests to open Epic, call epic_open. For an explicitly requested view, set module to workspace, index, or designer. For an explicitly new workspace, call create_workspace. " +
        "For requests to open, read, show or inspect a work item or workitem, call " + WorkItemTools.ReadName + ". " +
        "Pass known stable thread and project identities through context or epic/context metadata so Epic can resolve project defaults and thread exceptions. Never invent host IDs. " +
        "When choosing an unlinked workspace, link the thread and initialize its project default through workspace_context_link. If it returns requiresConfirmation, ask before retrying with confirmed=true. Never pin an inherited project selection merely by opening it. " +
        "Follow the selected tool's prerequisites. Report generation and storage use separate calls. Save reports only when the user requests it.";

    /// <summary>
    /// Keeps selection and runtime identity tied to this module.
    /// </summary>
    public const string ModuleId = "workspace";

    /// <inheritdoc/>
    public string Id => ModuleId;
    /// <summary>
    /// Names the Epic view by the hash of its built content, so a host drops its cached view exactly when the view changes.
    /// </summary>
    public const string AppUri = "ui://epic/workspace/" + AppContentVersion.Value + "/app.html";

    /// <inheritdoc/>
    public string AppResourceUri => AppUri;
    /// <inheritdoc/>
    public IReadOnlyCollection<McpFeature> Features => [
        ..SettingsTools.Features,
        ..WorkspaceTools.Names.Select(name => new McpFeature("tool", name)),
        ..WorkspaceContextTools.Names.Select(name => new McpFeature("tool", name)),
        new("tool", RepositoryChangesTools.ListName), new("tool", RepositoryChangesTools.PatchName), new("tool", RepositoryChangesTools.CommitsName),
        new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new(WorkspaceActions.Read, "workspace_open"), new(WorkspaceActions.Write, "workspace_launch")];

    /// <summary>
    /// Registers Workspace storage, provider access and hosted commit verification for the host.
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(_appModules);
        services.AddWorkspacePersistence(EpicDatabase.ResolvePath(), WorkspaceAccess.FromEnvironment());
        services.Configure<McpServerOptions>(options => options.ServerInstructions = string.Join("\r\n",
            new[] { options.ServerInstructions, ToolSelectionInstructions }.Where(instruction => !string.IsNullOrWhiteSpace(instruction))));
        services.AddSingleton<ConfigurationCatalog>();
        services.AddSingleton<WorkItemReports>();
        services.AddSingleton<WorkspaceRegistration>();
        services.AddSingleton<WorkspaceContextLinks>();
        services.AddSingleton<WorkspaceLinkSettings>();
        services.AddSingleton<IConfigurationOwner>(provider => provider.GetRequiredService<WorkspaceLinkSettings>());
        services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
        services.AddSingleton<IRepositoryDiffReader, GitRepositoryDiffReader>();
        services.AddSingleton<RepositoryChanges>();
        // Workspace owns the checkout binding and the provider adapters that verify an origin for it.
        services.TryAddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
        services.TryAddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
        services.TryAddSingleton<IWorkspaceHostedCommitVerifier, WorkspaceHostedCommitVerifier>();
        services.AddWorkspaceProviders();
        services.TryAddSingleton<IConfigurationStorage>(new SqliteSettingsStorageService(EpicDatabase.ResolvePath()));
        services.TryAddSingleton<IAdoSettingsService, AdoSettingsService>();
        // Workspace is mandatory and owns discovery, so optional modules never contribute a second ADO page.
        services.AddSingleton<IConfigurationOwner>(provider => new AdoSettingsPageService(provider.GetRequiredService<IAdoSettingsService>(), ReadAdoToken));
        services.TryAddSingleton(provider => AdoConnector.Create(
            async cancellationToken => (await provider.GetRequiredService<IAdoSettingsService>().GetSettingsAsync(cancellationToken)).OrganizationUrl,
            ReadAdoToken, "Set EPIC_ADO_PAT on the Epic host with Azure DevOps code and work item read access.", provider.GetService<TimeProvider>()));
        services.TryAddSingleton<IWorkItemReportService>(provider => provider.GetRequiredService<AdoConnector>().WorkItems);
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        SettingsTools.Register(server, AppUri);
        server.WithTools<WorkspaceTools>().WithTools<WorkItemTools>().WithTools<RepositoryChangesTools>().WithTools<WorkspaceContextTools>()
            .WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();
    }

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        WorkspaceProviders.VerifyCredentialScopes(services, services.GetService<ILogger<WorkspaceModule>>());
        await SqliteSettingsSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        await services.GetRequiredService<ConfigurationCatalog>().InitializeAsync(cancellationToken);
        await WorkspacePersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
    }

    /// <summary>
    /// Reads the credential at call time so settings and reports use one policy.
    /// </summary>
    internal static string? ReadAdoToken() => Environment.GetEnvironmentVariable("EPIC_ADO_PAT");
}
