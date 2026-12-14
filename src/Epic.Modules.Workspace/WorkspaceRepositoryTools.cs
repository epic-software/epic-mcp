using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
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
        "workspace_repository_link", "workspace_repository_link_abandon", "repository_clone", "workspace_repository_adoption_preview", "workspace_repository_adopt", CreateName,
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
        RunAsync([WorkspaceActions.Read], false, () => Task.FromResult(WorkspaceRepositoriesResult.From(
            overview.List(workspaceId, cancellationToken), authorization.Allows(WorkspaceActions.Write), authorization.Allows(WorkspaceActions.Checkout))));

    /// <summary>
    /// Reads one repository's worktrees and local comparison statistics.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops the repository read and cancels outstanding Git commands.</param>
    /// <param name="includeOutside">Whether to inspect statistics for worktrees outside the managed layout.</param>
    [McpServerTool(Name = "repository_worktrees_list", Title = "List repository worktrees", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryWorktreesResult))]
    [Description("Lists up to 50 Git worktrees and their local comparison statistics for a repository.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Worktrees(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, bool includeOutside = true) =>
        RunAsync([WorkspaceActions.Read], false,
            async () => RepositoryWorktreesResult.From(await overview.WorktreesAsync(workspaceId, repositoryId, cancellationToken, includeOutside)));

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
        RunAsync([WorkspaceActions.Write], true, () => sync.SyncAsync(workspaceId, cancellationToken, authorization.Allows(WorkspaceActions.Checkout)));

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
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CheckoutOperationResult))]
    [Description("Starts cloning a verified hosted repository. Poll workspace_repositories_list for completion.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Link(Guid workspaceId, string name, CancellationToken cancellationToken,
        string? shortKey = null, Guid? connectionId = null, string? locator = null, string? url = null) =>
        RunAsync([WorkspaceActions.Write, WorkspaceActions.Checkout], true, async () => CheckoutOperationResult.From(
            await linking.LinkAsync(new(workspaceId, RepositorySource.Parse(connectionId, locator, url), name, shortKey), cancellationToken)));

    /// <summary>
    /// Releases the pending link once its checkout has been moved out of the managed folder.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the pending link.</param>
    /// <param name="name">Name reserved by the pending link.</param>
    /// <param name="cancellationToken">Stops before the pending link is released.</param>
    [McpServerTool(Name = "workspace_repository_link_abandon", Title = "Abandon an interrupted repository link", ReadOnly = false,
        Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryLinkAbandonment))]
    [Description("Releases an interrupted link after its checkout has been moved out of the managed repositories folder.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> AbandonLink(Guid workspaceId, string name, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Write], true,
            async () => new RepositoryLinkAbandonment(await linking.AbandonAsync(workspaceId, name, cancellationToken)));

    /// <summary>
    /// Starts replacing a missing managed clone while preserving its repository ID.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Missing repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the clone after acceptance.</param>
    [McpServerTool(Name = "repository_clone", Title = "Clone a missing repository", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CheckoutOperationResult))]
    [Description("Starts replacing a missing managed clone. Poll workspace_repositories_list for completion.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Clone(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Checkout], true,
            () => Task.FromResult(CheckoutOperationResult.From(linking.Clone(workspaceId, repositoryId, cancellationToken))));

    /// <summary>
    /// Verifies the managed candidate before the app offers to change placement.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">ID of the repository whose checkout is external.</param>
    /// <param name="cancellationToken">Stops reading the checkout origins.</param>
    [McpServerTool(Name = "workspace_repository_adoption_preview", Title = "Check eligibility to adopt a managed clone", ReadOnly = true,
        Destructive = false, Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryAdoptionPreview))]
    [Description("Checks whether the managed clone matches the registered repository and reports why adoption is refused.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> PreviewAdoption(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        RunAsync([WorkspaceActions.Write], false, () => linking.PreviewAdoptionAsync(workspaceId, repositoryId, cancellationToken));

    /// <summary>
    /// Changes an external registration to use a matching clone in the managed folder.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">External repository ID from workspace_repositories_list.</param>
    /// <param name="cancellationToken">Stops before the assignment is updated.</param>
    [McpServerTool(Name = "workspace_repository_adopt", Title = "Adopt a managed clone", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryAdoptionResult))]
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
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryWorktreeResult))]
    [Description("Creates a managed worktree for an existing branch or for a new branch at a local revision.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Create(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, string? branch = null,
        string? newBranch = null, string? from = null) =>
        RunAsync([WorkspaceActions.Checkout], true, async () => RepositoryWorktreeResult.From(await worktrees.CreateAsync(
            new CreateWorktree(workspaceId, repositoryId, BranchSelection.Parse(branch, newBranch, from)), cancellationToken)));

    /// <summary>
    /// Removes an extra managed worktree or forgets a stale registration after any required approval.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="worktreeId">Opaque ID from repository_worktrees_list.</param>
    /// <param name="confirmation">Receipt returned by the preview, sent only after the user approved it.</param>
    /// <param name="forgetMissing">Selects metadata-only removal of a stale worktree registration.</param>
    /// <param name="cancellationToken">Stops the Git worktree operation.</param>
    [McpServerTool(Name = "repository_worktree_remove", Title = "Remove a repository worktree", ReadOnly = false, Destructive = true,
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(WorktreeRemoval))]
    [Description("Removes an extra managed worktree, or forgets a stale Git registration with forgetMissing. Work that would be lost requires a separate confirmation.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Remove(Guid workspaceId, Guid repositoryId, string worktreeId, CancellationToken cancellationToken,
        string? confirmation = null, bool forgetMissing = false) =>
        RunAsync([WorkspaceActions.Checkout], true, () => forgetMissing
            ? worktrees.ForgetMissingAsync(workspaceId, repositoryId, worktreeId, confirmation, cancellationToken)
            : worktrees.RemoveAsync(workspaceId, repositoryId, worktreeId, confirmation, cancellationToken));

    /// <summary>
    /// Removes managed checkout data and releases an assignment while retaining its repository history.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">Repository ID from workspace_repositories_list.</param>
    /// <param name="confirmation">Receipt returned by the preview, sent only after the user approved it.</param>
    /// <param name="cancellationToken">Stops the catalog release before commit. Epic restores quarantined data when the release fails.</param>
    [McpServerTool(Name = "workspace_repository_delete", Title = "Delete a workspace repository", ReadOnly = false, Destructive = true,
        Idempotent = false, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RepositoryDeletionResult))]
    [Description("Releases the repository assignment and removes managed checkout data after confirmation. Retains review and evidence records.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Delete(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, string? confirmation = null) =>
        RunAsync([WorkspaceActions.Write], true, async () =>
        {
            RepositoryDeletionOutcome outcome = await deletion.DeleteAsync(new(workspaceId, repositoryId, confirmation, false), cancellationToken);
            if (outcome.Result is null)
            {
                // Managed checkout data is on disk and nothing was touched yet. Removing it is a checkout operation, so the
                // demand refuses a caller without that permission and counts the operation, as it does for every checkout tool.
                authorization.Demand(WorkspaceActions.Checkout);
                outcome = await deletion.DeleteAsync(new(workspaceId, repositoryId, confirmation, true), cancellationToken);
            }

            return outcome.Result!;
        });

    private async Task<CallToolResult> RunAsync<T>(string[] actions, bool write, Func<Task<T>> operation)
    {
        return await WorkspaceToolEnvelope.Instance.RunAsync(authorization, actions, write, async () => ToolResults.Ok(await operation()));
    }
}
