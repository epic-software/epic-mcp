using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Exposes checkout comparisons and default-branch history to the Workspace app.
/// </summary>
/// <remarks>
/// The tools serve the Changes and Main activity pages. A patch is
/// read in bounded parts like every large text; the page reads on from <c>nextOffset</c> until it has the whole
/// patch. The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c>
/// text into the input schema.
/// </remarks>
[McpServerToolType]
internal sealed partial class RepositoryChangesTools(RepositoryChanges changes, RepositoryMainActivity activity,
    RepositoryMainActivityLinks activityLinks, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Keeps tool discovery and registration aligned for file lists.
    /// </summary>
    internal const string ListName = "repository_changes_list";

    /// <summary>
    /// Keeps tool discovery and registration aligned for file patches.
    /// </summary>
    internal const string PatchName = "repository_changes_patch";

    /// <summary>
    /// Declares the local commit search alongside the comparison tools.
    /// </summary>
    internal const string CommitsName = "repository_commits_list";

    /// <summary>
    /// Declares the app's read of the default branch history.
    /// </summary>
    internal const string MainActivityName = "repository_main_activity";

    /// <summary>
    /// Declares the optional hosted read for the displayed history.
    /// </summary>
    internal const string MainActivityLinksName = "repository_main_activity_links";

    /// <summary>
    /// Returns the files in one comparison without including source lines.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository, from workspace_open.</param>
    /// <param name="repositoryId">ID of a repository registered in that workspace, from workspace_open.</param>
    /// <param name="comparison">What to compare: workingTree for uncommitted changes, againstMain for commits against the default branch, previousCommit for the last commit, againstCommit for the head against the commit argument.</param>
    /// <param name="cancellationToken">Cancels the Git read.</param>
    /// <param name="commit">SHA or reference of a local commit, from repository_commits_list; required for againstCommit and ignored otherwise.</param>
    /// <param name="worktreeId">Opaque worktree ID from repository_worktrees_list. Omit it to use the registered checkout.</param>
    /// <returns>The comparison endpoints and the changed files.</returns>
    [McpServerTool(Name = ListName, Title = "List repository changes", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RepositoryChangeListResult))]
    [Description("Lists files in the selected repository checkout. Comparison is workingTree, againstMain, previousCommit or againstCommit. Pass commit for againstCommit.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> List(Guid workspaceId, Guid repositoryId, RepositoryComparison comparison, CancellationToken cancellationToken, string? commit = null, string? worktreeId = null) =>
        Read(async () => RepositoryChangeListResult.From(await changes.ListAsync(workspaceId, repositoryId, ComparisonName(comparison), commit, cancellationToken, worktreeId)));

    /// <summary>
    /// Reads one part of one file's patch from the layer and endpoints selected in the list.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository, from workspace_open.</param>
    /// <param name="repositoryId">ID of a repository registered in that workspace, from workspace_open.</param>
    /// <param name="layer">Layer of the file, from the layer of a file in repository_changes_list.</param>
    /// <param name="path">Repository-relative path of the file, from repository_changes_list.</param>
    /// <param name="headCommit">headCommit of the same repository_changes_list result; null when that result had none.</param>
    /// <param name="baseCommit">baseCommit of the same repository_changes_list result; null when that result had none.</param>
    /// <param name="comparison">The comparison the file list was read with.</param>
    /// <param name="cancellationToken">Cancels the Git reads.</param>
    /// <param name="commit">The commit the file list was read with for againstCommit; omit it otherwise.</param>
    /// <param name="offset">Character position in the patch to start at.</param>
    /// <param name="limit">Most characters of the patch to return.</param>
    /// <param name="patchDigest">Digest from the first part, required when offset is greater than zero.</param>
    /// <param name="worktreeId">Opaque worktree ID from repository_worktrees_list. Omit it to use the registered checkout.</param>
    /// <returns>One part of the patch, or the state of a file without a text patch.</returns>
    [McpServerTool(Name = PatchName, Title = "Read a file patch", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RepositoryPatchResult))]
    [Description("Reads a file patch in parts. Pass the layer, path, comparison, commit, headCommit and baseCommit values from the list. To continue, pass window.nextOffset and the first part's patchDigest.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Patch(Guid workspaceId, Guid repositoryId, ChangeLayer layer, string path,
        string? headCommit, string? baseCommit, RepositoryComparison comparison, CancellationToken cancellationToken, string? commit = null,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        string? patchDigest = null, string? worktreeId = null) =>
        Read(async () => RepositoryPatchResult.From(await changes.PatchAsync(workspaceId, repositoryId, LayerName(layer), path, headCommit, baseCommit,
            ComparisonName(comparison), commit, cancellationToken, worktreeId), offset, limit, patchDigest));

    /// <summary>
    /// Suggests commits by message or SHA from locally available history.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository, from workspace_open.</param>
    /// <param name="repositoryId">ID of a repository registered in that workspace, from workspace_open.</param>
    /// <param name="cancellationToken">Cancels the Git read.</param>
    /// <param name="query">Text to find in commit messages, or a commit SHA, at most 200 characters. Omit it to list the newest commits.</param>
    /// <param name="worktreeId">Opaque worktree ID from repository_worktrees_list. Omit it to use the registered checkout.</param>
    /// <returns>Up to 40 matching local commits.</returns>
    [McpServerTool(Name = CommitsName, Title = "Find local commits", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RepositoryCommitsResult))]
    [Description("Lists up to 40 local commits. Query matches commit messages or an available commit SHA.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> Commits(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, string? query = null, string? worktreeId = null) =>
        Read(async () => RepositoryCommitsResult.From(await changes.CommitsAsync(workspaceId, repositoryId, query, cancellationToken, worktreeId)));

    /// <summary>
    /// Shows how commits entered the default branch of a registered checkout.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">ID of a repository registered in that workspace.</param>
    /// <param name="cancellationToken">Cancels the Git read.</param>
    /// <returns>Recent first-parent commits from the checkout.</returns>
    [McpServerTool(Name = MainActivityName, Title = "Read main activity", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(RepositoryMainActivityResult))]
    [Description("Reads up to 25 first-parent commits on a registered checkout's locally available default branch.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> MainActivity(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        Read(async () => RepositoryMainActivityResult.From(await activity.ReadAsync(workspaceId, repositoryId, cancellationToken)));

    /// <summary>
    /// Looks up verified hosted links without delaying the local history.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that registered the repository.</param>
    /// <param name="repositoryId">ID of a repository registered in that workspace.</param>
    /// <param name="baseRef">The default ref shown in repository_main_activity.</param>
    /// <param name="headCommit">Full SHA of the first displayed commit.</param>
    /// <param name="cancellationToken">Cancels the optional link read.</param>
    /// <returns>Verified links keyed by full commit SHA from the displayed snapshot.</returns>
    [McpServerTool(Name = MainActivityLinksName, Title = "Read main activity links", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(RepositoryMainActivityLinksResult))]
    [Description("Reads verified browser links for the displayed Main activity snapshot through its registered provider.")]
    [McpAppUi(ResourceUri = WorkspaceModule.AppUri, Visibility = [McpUiToolVisibility.App])]
    public partial Task<CallToolResult> MainActivityLinks(Guid workspaceId, Guid repositoryId, string baseRef, string headCommit,
        CancellationToken cancellationToken) =>
        Read(async () => RepositoryMainActivityLinksResult.From(
            await activityLinks.ReadAsync(workspaceId, repositoryId, baseRef, headCommit, cancellationToken)));

    private Task<CallToolResult> Read<T>(Func<Task<T>> read) =>
        WorkspaceToolEnvelope.Instance.RunAsync(authorization, [WorkspaceActions.Read], writes: false, async () => ToolResults.Ok(await read())).AsTask();

    private static string ComparisonName(RepositoryComparison comparison) => comparison switch
    {
        RepositoryComparison.WorkingTree => "workingTree",
        RepositoryComparison.AgainstMain => "againstMain",
        RepositoryComparison.PreviousCommit => "previousCommit",
        RepositoryComparison.AgainstCommit => "againstCommit",
        _ => throw new RepositoryChangesException("Choose Working tree, Default branch, Previous commit, or Select commit.")
    };

    private static string LayerName(ChangeLayer layer) => layer switch
    {
        ChangeLayer.Committed => "committed",
        ChangeLayer.Staged => "staged",
        ChangeLayer.Unstaged => "unstaged",
        ChangeLayer.Conflict => "conflict",
        _ => throw new RepositoryChangesException("Choose a valid change layer.")
    };
}
