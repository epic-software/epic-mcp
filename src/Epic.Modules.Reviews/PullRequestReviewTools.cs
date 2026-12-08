using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes pull request browsing and review retention as MCP tools, with or without an app host.
/// </summary>
/// <remarks>
/// An instance serves one call. Every tool demands its capability first. The class and its tool methods are
/// <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the input schema.
/// </remarks>
/// <param name="reviews">The pull request review use cases.</param>
/// <param name="catalog">The repository pull request catalog use case.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
/// <param name="worktreeEligibility">Workspace's checkout eligibility query, when installed.</param>
internal sealed partial class PullRequestReviewTools(IPullRequestReviewService reviews, IRepositoryPullRequestService catalog, ICapabilityAuthorization authorization,
    IWorkspaceWorktreeEligibility? worktreeEligibility = null)
{
    /// <summary>
    /// The name of the tool that lists the retained reviews of a workspace.
    /// </summary>
    internal const string ListName = "reviews_list";

    private const string CatalogName = "reviews_catalog";
    private const string ReviewName = "reviews_pull_request_review";
    private const string DetailName = "reviews_pull_request_detail";

    /// <summary>
    /// Declares the tools this class registers, also without a selected app host.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features => ReviewsToolSurface<PullRequestReviewTools>.Features;

    /// <summary>
    /// Registers the tools and attaches the Workspace app when that module is selected.
    /// </summary>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">The app resource the tools attach to, or null without an app host.</param>
    internal static void Register(IMcpServerBuilder server, string? resourceUri) =>
        ReviewsToolSurface<PullRequestReviewTools>.Register(server, resourceUri, McpUiToolVisibility.Model, McpUiToolVisibility.App);

    /// <summary>
    /// Lists the registered repositories of a workspace with their active provider pull requests.
    /// </summary>
    /// <remarks>
    /// Each repository is a separate provider read. When the request carries a progress token, one progress
    /// notification follows each repository, so a client sees the catalog advance; without a token the SDK drops
    /// the reports.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace whose registered repositories are browsed, from workspace_catalog.</param>
    /// <param name="progress">Receives one report per repository read; bound by the SDK to the request's progress token.</param>
    /// <param name="cancellationToken">Cancels catalog and provider reads.</param>
    /// <returns>One entry per repository, or an error result.</returns>
    [McpServerTool(Name = CatalogName, Title = "List pull requests of workspace repositories", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(PullRequestCatalogResult))]
    [Description("Lists the repositories registered in a workspace with their active pull requests on GitHub or Azure DevOps, without retaining reviews. " +
        "A repository whose provider cannot be read carries the reason in loadError. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> ListCatalogAsync(Guid workspaceId, IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Query], async () =>
            ToolResults.Ok(PullRequestCatalogResult.From(await catalog.ListAsync(workspaceId, new CatalogProgress(progress), cancellationToken))));

    /// <summary>
    /// Lists the pull requests retained for review in a workspace.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose retained reviews are listed, from workspace_catalog.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>The retained review identities, or an error result.</returns>
    [McpServerTool(Name = ListName, Title = "List retained pull request reviews", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(RetainedPullRequestReviewsResponse))]
    [Description("Lists the pull requests retained for review in a workspace, by repository ID and provider identity. Reads only local data.")]
    public partial Task<CallToolResult> ListReviewsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Query], async () =>
            new RetainedPullRequestReviewsResponse(await reviews.ListAsync(workspaceId, cancellationToken)));

    /// <summary>
    /// Retains a provider pull request for review.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace to review in, from workspace_catalog.</param>
    /// <param name="repositoryId">ID of the registered repository the pull request targets, from workspace_catalog or reviews_catalog.</param>
    /// <param name="identity">The pull request to retain: the identity of an entry in reviews_catalog, passed unchanged.</param>
    /// <param name="cancellationToken">Cancels admission, provider reads and retention.</param>
    /// <returns>The provider summary, marked local, or an error result.</returns>
    [McpServerTool(Name = ReviewName, Title = "Retain a pull request for review", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(PullRequestReviewResult))]
    [Description("Reads a pull request from its provider again and retains it for review in the workspace. Retaining it again changes nothing. " +
        ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> ReviewAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Register], async () =>
            ToolResults.Ok(PullRequestReviewResult.From(await reviews.ReviewAsync(workspaceId, repositoryId, identity, cancellationToken))));

    /// <summary>
    /// Reads the provider evidence of a pull request that is retained for review.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that retains the review, from workspace_catalog.</param>
    /// <param name="repositoryId">ID of the registered repository the pull request targets, from workspace_catalog or reviews_list.</param>
    /// <param name="identity">The retained pull request: the identity from reviews_list or reviews_pull_request_review, passed unchanged.</param>
    /// <param name="cancellationToken">Cancels catalog, storage and provider reads.</param>
    /// <returns>The repository and the current provider evidence, or an error result.</returns>
    [McpServerTool(Name = DetailName, Title = "Read a retained pull request", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(PullRequestDetailResult))]
    [Description("Reads the current provider evidence of a pull request already retained for review: description, branches, commits, changed files, " +
        "reviewers, policies and discussion counts. Retain it first with reviews_pull_request_review. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> ReadDetailAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Read], async () =>
        {
            RepositoryPullRequestDetail observed = await reviews.DetailAsync(workspaceId, repositoryId, identity, cancellationToken);
            var detail = PullRequestDetailResult.From(observed);
            ReviewWorktreeEligibility eligibility = ReadWorktreeEligibility(workspaceId, repositoryId, cancellationToken);
            return ToolResults.Ok(detail with
            {
                CanOpenWorktree = eligibility == ReviewWorktreeEligibility.Ready && observed.ProviderCanOpenWorktree,
                WorktreeUnavailableReason = eligibility switch
                {
                    ReviewWorktreeEligibility.RequiresManagedCheckout => "Adopt a matching managed checkout in Repositories to open a worktree.",
                    ReviewWorktreeEligibility.Ready when !observed.ProviderCanOpenWorktree => "This pull request provider cannot open worktrees.",
                    ReviewWorktreeEligibility.MissingCheckout => "Restore the managed checkout in Repositories to open a worktree.",
                    _ => null
                }
            });
        });

    private ReviewWorktreeEligibility ReadWorktreeEligibility(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        if (!authorization.Allows(WorkspaceActions.Checkout) || worktreeEligibility is null)
        {
            return ReviewWorktreeEligibility.Unavailable;
        }

        try
        {
            return worktreeEligibility.Resolve(workspaceId, repositoryId, cancellationToken).Eligibility;
        }
        catch (WorkspaceStorageException)
        {
            return ReviewWorktreeEligibility.Unavailable;
        }
    }

    // Turns the application's per-repository report into an MCP progress value: the count read so far of the total.
    private sealed class CatalogProgress(IProgress<ProgressNotificationValue> target) : IProgress<RepositoryCatalogProgress>
    {
        public void Report(RepositoryCatalogProgress value) => target.Report(new ProgressNotificationValue
        {
            Progress = value.Completed,
            Total = value.Total,
            Message = $"Read pull requests of {value.RepositoryName} ({value.Completed} of {value.Total})."
        });
    }
}
