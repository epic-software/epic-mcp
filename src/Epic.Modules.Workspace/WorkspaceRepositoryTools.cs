using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Exposes repository overview, linking and managed worktree operations through the Workspace capability boundary.
/// </summary>
[McpServerToolType]
internal sealed partial class WorkspaceRepositoryTools(RepositoryOverview overview, RepositoryCandidates candidates, RepositorySync sync,
    RepositoryLinking linking, RepositoryWorktrees worktrees, RepositoryDeletion deletion, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the repository overview tool.
    /// </summary>
    internal const string ListName = "workspace_repositories_list";

    /// <summary>
    /// Names the worktree creation tool used to advertise checkout permission.
    /// </summary>
    internal const string CreateName = "repository_worktree_create";

    /// <summary>
    /// Declares every tool registered by the repository surface.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } =
    [
        ListName, "repository_worktrees_list", "workspace_repository_candidates_list", "workspace_repositories_sync",
        "workspace_repository_link", "repository_clone", "workspace_repository_adopt", CreateName,
        "repository_worktree_remove", "workspace_repository_delete"
    ];

    /// <summary>
    /// Lists registered repositories and checkout availability without starting Git.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace to open.</param>
    /// <param name="cancellationToken">Stops the catalog read before the overview is returned.</param>
    [McpServerTool(Name = ListName, Title = "List workspace repositories", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceRepositoriesResult))]
    [Description("Lists repositories, managed checkout state and outstanding checkout operations without running Git.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> List(Guid workspaceId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Read], false, () =>
        {
            WorkspaceRepositoryOverview result = overview.List(workspaceId, cancellationToken);
            return Task.FromResult(new WorkspaceRepositoriesResult(result.Folder, result.Repositories, result.Untracked, result.Operations,
                authorization.Allows(WorkspaceActions.Write), authorization.Allows(WorkspaceActions.Checkout)));
        });

    /// <summary>
    /// Reads one repository's worktrees and local comparison statistics.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops the repository read and cancels outstanding Git commands.</param>
    [McpServerTool(Name = "repository_worktrees_list", Title = "List repository worktrees", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryOverviewWorktrees))]
    [Description("Lists up to 50 Git worktrees and their local comparison statistics for a repository.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Worktrees(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Read], false, () => overview.WorktreesAsync(workspaceId, repositoryId, cancellationToken));

    /// <summary>
    /// Lists visible repositories that the workspace can link.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose provider connections to list.</param>
    /// <param name="cancellationToken">Stops outstanding requests to the configured providers.</param>
    [McpServerTool(Name = "workspace_repository_candidates_list", Title = "List repositories available to link", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryCandidateList))]
    [Description("Lists hosted repositories under the workspace's provider grants and reports each connection's failure separately.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Candidates(Guid workspaceId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Read], false, () => candidates.ListAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Tracks clones already present in the workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose managed repositories folder to scan.</param>
    /// <param name="cancellationToken">Stops before the next checkout assignment is committed.</param>
    [McpServerTool(Name = "workspace_repositories_sync", Title = "Sync workspace repositories", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositorySyncResult))]
    [Description("Registers clones Epic finds in the workspace's managed repositories folder.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Sync(Guid workspaceId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Write], true, () => sync.SyncAsync(workspaceId, cancellationToken));

    /// <summary>
    /// Starts a clone so the repository can become a tracked checkout.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that will own the checkout.</param>
    /// <param name="name">Name for the checkout directory, one portable segment without a leading period.</param>
    /// <param name="shortKey">Optional compact label for the repository.</param>
    /// <param name="connectionId">Provider connection from the candidate list. Supply with locator, or use url instead.</param>
    /// <param name="locator">Repository locator from the candidate list.</param>
    /// <param name="url">HTTPS repository address to resolve through a supported provider.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the clone after acceptance.</param>
    [McpServerTool(Name = "workspace_repository_link", Title = "Link a workspace repository", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CheckoutOperationState))]
    [Description("Starts cloning a verified hosted repository. Poll workspace_repositories_list for completion.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Link(Guid workspaceId, string name, CancellationToken cancellationToken,
        string? shortKey = null, Guid? connectionId = null, string? locator = null, string? url = null) =>
        RunAsync([WorkspaceActions.Write, WorkspaceActions.Checkout], true,
            () => linking.LinkAsync(workspaceId, connectionId, locator, url, name, shortKey, cancellationToken));

    /// <summary>
    /// Starts replacing a missing managed clone while preserving its repository ID.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Missing repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the clone after acceptance.</param>
    [McpServerTool(Name = "repository_clone", Title = "Clone a missing repository", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CheckoutOperationState))]
    [Description("Starts replacing a missing managed clone. Poll workspace_repositories_list for completion.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Clone(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Checkout], true, () => Task.FromResult(linking.Clone(workspaceId, repositoryId, cancellationToken)));

    /// <summary>
    /// Changes an external registration to use a matching clone in the managed folder.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">External repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops before the assignment is updated.</param>
    [McpServerTool(Name = "workspace_repository_adopt", Title = "Adopt a managed clone", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryAdoptionResult))]
    [Description("Uses an existing managed clone in place of the previously registered external checkout.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Adopt(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Write], true, async () => new RepositoryAdoptionResult(await linking.AdoptAsync(workspaceId, repositoryId, cancellationToken)));

    /// <summary>
    /// Opens a managed worktree for a local branch.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="branch">Existing local branch to open. Omit when creating a branch.</param>
    /// <param name="newBranch">Name of a new branch to create. Supply with from.</param>
    /// <param name="from">Starting commit or ref already present in the checkout.</param>
    /// <param name="cancellationToken">Stops the Git worktree operation.</param>
    [McpServerTool(Name = CreateName, Title = "Create a repository worktree", ReadOnly = false, Destructive = false,
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(OverviewWorktree))]
    [Description("Creates a managed worktree for an existing branch or for a new branch at a local revision.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Create(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, string? branch = null,
        string? newBranch = null, string? from = null) =>
        RunAsync([WorkspaceActions.Checkout], true, () => worktrees.CreateAsync(workspaceId, repositoryId, branch, newBranch, from, cancellationToken));

    /// <summary>
    /// Removes an extra managed worktree after any required approval.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="worktreeId">Opaque ID from repository_worktrees_list.</param>
    /// <param name="discardChanges">True only after the user confirms discarding uncommitted changes.</param>
    /// <param name="cancellationToken">Stops the Git worktree operation.</param>
    [McpServerTool(Name = "repository_worktree_remove", Title = "Remove a repository worktree", ReadOnly = false, Destructive = true,
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorktreeRemoval))]
    [Description("Removes an extra managed worktree. Uncommitted changes require a separate confirmation.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Remove(Guid workspaceId, Guid repositoryId, string worktreeId, CancellationToken cancellationToken,
        bool discardChanges = false) =>
        RunAsync([WorkspaceActions.Checkout], true, () => worktrees.RemoveAsync(workspaceId, repositoryId, worktreeId, discardChanges, cancellationToken));

    /// <summary>
    /// Removes managed checkout data and releases an assignment while retaining its repository history.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="discardWork">True only after the user confirms discarding locally retained work.</param>
    /// <param name="cancellationToken">Stops the catalog release before commit. Epic restores quarantined data when the release fails.</param>
    [McpServerTool(Name = "workspace_repository_delete", Title = "Delete a workspace repository", ReadOnly = false, Destructive = true,
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryDeletionResult))]
    [Description("Releases the repository assignment and removes managed checkout data after confirmation. Retains review and evidence records.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Delete(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, bool discardWork = false) =>
        RunAsync([WorkspaceActions.Write], true, () => deletion.DeleteAsync(workspaceId, repositoryId, discardWork,
            () => authorization.Demand(WorkspaceActions.Checkout), cancellationToken));

    private async Task<CallToolResult> RunAsync<T>(string[] actions, bool write, Func<Task<T>> operation)
    {
        CallToolResult result = await WorkspaceToolEnvelope.Instance.RunAsync(authorization, actions, async () => ToolResults.Ok(await operation()));
        return write ? WorkspaceToolEnvelope.Write(result) : result;
    }
}

/// <summary>
/// Adds the current caller's available mutation actions to the repository overview.
/// </summary>
/// <param name="Folder">Workspace folder if configured and valid.</param>
/// <param name="Repositories">Tracked workspace repositories.</param>
/// <param name="Untracked">Discovered checkouts not assigned to the workspace yet.</param>
/// <param name="Operations">Pending operations and their last safe failures.</param>
/// <param name="CanWrite">Whether the caller may change workspace state.</param>
/// <param name="CanCheckout">Whether the caller may write to managed checkouts.</param>
internal sealed record WorkspaceRepositoriesResult(string? Folder, RepositoryOverviewEntry[] Repositories, string[] Untracked,
    CheckoutOperationState[] Operations, bool CanWrite, bool CanCheckout);

/// <summary>
/// Confirms that the repository now uses the managed clone.
/// </summary>
/// <param name="Adopted">Whether the assignment now resolves to the managed clone.</param>
internal sealed record RepositoryAdoptionResult(bool Adopted);
