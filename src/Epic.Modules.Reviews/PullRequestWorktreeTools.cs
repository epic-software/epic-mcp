using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes a detached pull request checkout to users allowed to read Reviews and write workspace checkouts.
/// </summary>
internal sealed partial class PullRequestWorktreeTools(PullRequestWorktrees worktrees, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Identifies the tool that opens a pull request in a workspace worktree.
    /// </summary>
    internal const string Name = "reviews_pull_request_worktree";

    /// <summary>
    /// Registers the tool for models and for the Workspace app when hosted.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string? resourceUri) =>
        ReviewsToolSurface<PullRequestWorktreeTools>.Register(server, resourceUri, McpUiToolVisibility.Model, McpUiToolVisibility.App);

    /// <summary>
    /// Opens the selected pull request at its verified head in a detached worktree.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the linked repository.</param>
    /// <param name="repositoryId">ID of the linked repository the pull request targets.</param>
    /// <param name="identity">The pull request identity returned by the Reviews catalog or retained review.</param>
    /// <param name="cancellationToken">Stops provider resolution and any in-progress Git subprocesses.</param>
    [McpServerTool(Name = Name, Title = "Open pull request in worktree", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(WorkspaceReviewWorktree))]
    [Description("Creates a detached worktree only after fetching the exact commit reported for the selected pull request.")]
    public partial Task<CallToolResult> OpenAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity,
        CancellationToken cancellationToken) => ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Read, WorkspaceActions.Checkout],
            async () => await worktrees.OpenAsync(workspaceId, repositoryId, identity, cancellationToken), writes: true);
}
