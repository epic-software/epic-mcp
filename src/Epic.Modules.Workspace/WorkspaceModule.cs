using Epic.Configuration;
using Epic.Database.Maintenance;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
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
public sealed partial class WorkspaceModule : IMcpModule, IMcpAppHost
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
        "For requests to open Epic, call epic_open. For an explicitly requested view, set module to workspace, index, or designer. For an explicitly new workspace, call workspace_create. " +
        "For requests to open, read, show or inspect a work item or workitem, call " + WorkItemTools.ReadName + ". " +
        "Pass known stable thread and project identities through context or epic/context metadata so Epic can resolve project defaults and thread exceptions. Never invent host IDs. " +
        "When choosing an unlinked workspace, link the thread and initialize its project default through workspace_context_link. " +
        "A selectionSource of recent is a fallback from the last selection on this host account, not a choice made in this chat: do not link it or write to it until the person chooses that workspace. " +
        "If the installation asks before linking, Epic asks the user through the client; a result with requiresConfirmation means the client could not ask, so ask the user and call again with confirmed=true only after they agree. " +
        "Never pin an inherited project selection merely by opening it. " +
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
        ..WorkspaceRepositoryTools.Names.Select(name => new McpFeature("tool", name)),
        new("tool", RepositoryChangesTools.ListName), new("tool", RepositoryChangesTools.PatchName), new("tool", RepositoryChangesTools.CommitsName),
        new("resource", "workspace_app"), new("resource", "workspace_diagram_renderer")];
    /// <inheritdoc/>
    public IReadOnlyCollection<string> LoopbackOnlyActions => [WorkspaceActions.Delete];

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new(WorkspaceActions.Read, "workspace_open"), new(WorkspaceActions.Write, "workspace_launch"),
        new(WorkspaceActions.Checkout, WorkspaceRepositoryTools.CreateName)];

    /// <summary>
    /// Registers Workspace storage, provider access and hosted commit verification for the host.
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(_appModules);
        string database = EpicDatabase.ResolvePath();
        var access = WorkspaceAccess.FromEnvironment();
        services.AddWorkspacePersistence(database, access);
        services.AddWorkspaceDeletion(EpicDatabase.ConfiguredPath(), access);
        services.AddSingleton<DeleteWorkspace>();
        services.AddSingleton<IWorkspaceDeletionManagement>(provider => provider.GetRequiredService<DeleteWorkspace>());
        services.AddServerInstructions(ToolSelectionInstructions);
        services.AddSingleton<ConfigurationCatalog>();
        services.AddSingleton<WorkItemReports>();
        services.AddSingleton<WorkspaceRegistration>();
        services.AddSingleton<WorkspaceContextLinks>();
        services.AddSingleton<WorkspaceLaunch>();
        services.AddSingleton<WorkspaceLinkSettings>();
        services.AddSingleton<IConfigurationOwner>(provider => provider.GetRequiredService<WorkspaceLinkSettings>());
        services.AddSingleton<IRepositoryFolders, RepositoryFolderBrowser>();
        services.AddSingleton<WorkspaceFolders>();
        services.AddSingleton<IWorkspaceConfigurationOwner, WorkspaceFolderSettings>();
        ConfigureRepositoryServices(services);
        // Workspace owns the checkout binding and the provider adapters that verify an origin for it.
        services.TryAddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
        services.TryAddSingleton<IWorkspaceHostedCommitVerifier, WorkspaceHostedCommitVerifier>();
        services.AddProviderAccess(EpicDatabase.ResolvePath());
    }

    /// <summary>
    /// Registers the repository workflows and their local Git adapters.
    /// </summary>
    internal static void ConfigureRepositoryServices(IServiceCollection services)
    {
        services.AddSingleton<IRepositoryDiffReader, GitRepositoryDiffReader>();
        services.AddSingleton<IWorkspaceFolderFiles, WorkspaceFolderFiles>();
        services.TryAddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
        services.AddSingleton<RepositoryChanges>();
        services.AddSingleton<WorkspaceCheckoutFiles>();
        services.AddSingleton<IWorkspaceCheckoutFiles>(provider => provider.GetRequiredService<WorkspaceCheckoutFiles>());
        services.AddSingleton<IWorkspaceDeletionFiles>(provider => provider.GetRequiredService<WorkspaceCheckoutFiles>());
        services.AddSingleton<IRepositoryWorktreeReader, GitWorktreeReader>();
        services.AddSingleton<GitCheckoutWriter>();
        services.AddSingleton<IRepositoryCheckoutWriter>(provider => provider.GetRequiredService<GitCheckoutWriter>());
        services.AddSingleton<IRepositoryCloneWriter>(provider => provider.GetRequiredService<GitCheckoutWriter>());
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ICheckoutOperationScheduler, CheckoutOperationRunner>();
        services.AddSingleton<CheckoutOperations>();
        services.AddSingleton<RepositoryOverview>();
        services.AddSingleton<RepositoryCandidates>();
        services.AddSingleton<RepositoryTracking>();
        services.AddSingleton<RepositorySync>();
        services.AddSingleton<RepositoryLinking>();
        services.AddSingleton<RepositoryWorktrees>();
        services.AddSingleton<IWorkspaceWorktrees>(provider => provider.GetRequiredService<RepositoryWorktrees>());
        services.AddSingleton<WorkspaceCheckoutAccess>();
        services.AddSingleton<IWorkspaceCheckoutLookup>(provider => provider.GetRequiredService<WorkspaceCheckoutAccess>());
        services.AddSingleton<IWorkspaceWorktreeEligibility>(provider => provider.GetRequiredService<WorkspaceCheckoutAccess>());
        services.AddSingleton<RepositoryDeletion>();
    }

    /// <inheritdoc/>
    public void ConfigureMcp(IMcpServerBuilder server)
    {
        SettingsTools.Register(server, AppUri);
        server.WithTools<WorkspaceTools>().WithTools<WorkItemTools>().WithTools<RepositoryChangesTools>().WithTools<WorkspaceRepositoryTools>().WithTools<WorkspaceContextTools>()
            .WithResources([WorkspaceResource.Create(), WorkspaceResource.CreateDiagramRenderer()]).WithMcpApps();
    }

    /// <inheritdoc/>
    public async ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        WorkspaceProviders.VerifyCredentialScopes(services, services.GetService<ILogger<WorkspaceModule>>());
        await SqliteSettingsSchemaService.VerifyReadyAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        await services.GetRequiredService<ConfigurationCatalog>().InitializeAsync(cancellationToken);
        await WorkspacePersistence.VerifySchemaAsync(EpicDatabase.ResolvePath(), cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        IWorkspaceCatalogQueryService catalog = services.GetRequiredService<IWorkspaceCatalogQueryService>();
        CheckoutOperations operations = services.GetRequiredService<CheckoutOperations>();
        ILogger<WorkspaceModule>? logger = services.GetService<ILogger<WorkspaceModule>>();
        services.GetRequiredService<DeleteWorkspace>().Recover(error =>
        {
            if (logger is not null)
            {
                LogWorkspaceDeletionRecovery(logger, error);
            }
        });
        foreach (WorkspaceSummary workspace in catalog.ListWorkspaces(cancellationToken: cancellationToken))
        {
            operations.RecoverWorkspace(workspace.Id, error =>
            {
                if (logger is not null)
                {
                    LogRecoveryFailure(logger, workspace.Id, error);
                }
            }, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "An interrupted checkout deletion still needs recovery in workspace {WorkspaceId}.")]
    private static partial void LogRecoveryFailure(ILogger logger, Guid workspaceId, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "An interrupted workspace deletion still needs recovery.")]
    private static partial void LogWorkspaceDeletionRecovery(ILogger logger, Exception error);
}
