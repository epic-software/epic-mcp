using Epic.Configuration;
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
    private readonly string _databasePath;
    private readonly EpicAppModules _appModules;

    /// <summary>
    /// Creates the Workspace module on the database it is given, with its default standalone app configuration.
    /// </summary>
    /// <param name="databasePath">
    /// The absolute path of the database. The host that composes the module supplies it: the module reads no
    /// database path from the process and has no default.
    /// </param>
    /// <exception cref="ArgumentException">The database path is null, blank or not absolute.</exception>
    public WorkspaceModule(string databasePath) : this(databasePath, [ModuleId], null)
    {
    }

    /// <summary>
    /// Creates the Workspace module on the database it is given, with the host's visible app modules.
    /// </summary>
    /// <param name="databasePath">
    /// The absolute path of the database. The host that composes the module supplies it: the module reads no
    /// database path from the process and has no default.
    /// </param>
    /// <param name="enabledAppModules">The views this host enables, in switcher order.</param>
    /// <param name="defaultAppModule">The view that opens when a launch names none, or <see langword="null"/> for the first enabled view.</param>
    /// <param name="indexConnected">
    /// Whether the Index module offers the indexes on a host next to the local ones. The launch tells the view, so
    /// the Index view can show a page for each.
    /// </param>
    /// <exception cref="ArgumentException">The database path is null, blank or not absolute.</exception>
    public WorkspaceModule(string databasePath, string[] enabledAppModules, string? defaultAppModule, bool indexConnected = false)
    {
        _databasePath = EpicDatabase.RequirePath(databasePath);
        _appModules = new(enabledAppModules, defaultAppModule, indexConnected);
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
    public IReadOnlyCollection<ModuleCapability> Capabilities => [
        new(WorkspaceActions.Read, "workspace_open"), new(WorkspaceActions.Write, "workspace_launch"),
        new(WorkspaceActions.Checkout, WorkspaceRepositoryTools.CreateName)];

    /// <summary>
    /// Registers Workspace storage, provider access and hosted commit verification for the host.
    /// </summary>
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton(_appModules);
        services.AddWorkspacePersistence(_databasePath, WorkspaceAccess.FromEnvironment());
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
        services.AddProviderAccess(_databasePath);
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
        services.AddSingleton<IWorkspaceCheckoutFiles, WorkspaceCheckoutFiles>();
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
        await SqliteSettingsSchemaService.VerifyReadyAsync(_databasePath, cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        await services.GetRequiredService<ConfigurationCatalog>().InitializeAsync(cancellationToken);
        await WorkspacePersistence.VerifySchemaAsync(_databasePath, cancellationToken, services.GetService<ILogger<WorkspaceModule>>());
        IWorkspaceCatalogQueryService catalog = services.GetRequiredService<IWorkspaceCatalogQueryService>();
        CheckoutOperations operations = services.GetRequiredService<CheckoutOperations>();
        ILogger<WorkspaceModule>? logger = services.GetService<ILogger<WorkspaceModule>>();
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
}
