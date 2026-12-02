using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes pull request browsing and review retention as MCP tools, with or without an app host.
/// </summary>
/// <remarks>An instance serves one call. Every tool demands its capability first.</remarks>
/// <param name="reviews">The pull request review use cases.</param>
/// <param name="catalog">The repository pull request catalog use case.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class PullRequestReviewTools(IPullRequestReviewService reviews, IRepositoryPullRequestService catalog, ICapabilityAuthorization authorization)
{
    private const string CatalogName = "reviews_catalog";
    private const string ListName = "reviews_list";
    private const string ReviewName = "reviews_pull_request_review";
    private const string DetailName = "reviews_pull_request_detail";

    /// <summary>
    /// Declares the tools this class registers, also without a selected app host.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
        [new("tool", CatalogName), new("tool", ListName), new("tool", ReviewName), new("tool", DetailName)];

    /// <summary>
    /// Registers the tools and attaches the Workspace app when that module is selected.
    /// </summary>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">The app resource the tools attach to, or null without an app host.</param>
    internal static void Register(IMcpServerBuilder server, string? resourceUri)
    {
        string[] methods = [nameof(ListCatalogAsync), nameof(ListReviewsAsync), nameof(ReviewAsync), nameof(ReadDetailAsync)];
        server.WithTools(methods.Select(method =>
        {
            var tool = McpServerTool.Create(typeof(PullRequestReviewTools).GetMethod(method)!,
                context => ActivatorUtilities.CreateInstance<PullRequestReviewTools>(context.Services!));
            if (resourceUri is not null)
            {
                McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App] });
            }

            return tool;
        }));
    }

    /// <summary>
    /// Lists the registered repositories of a workspace with their active provider pull requests.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories are browsed.</param>
    /// <param name="cancellationToken">Cancels catalog and provider reads.</param>
    /// <returns>One entry per repository, or an error result.</returns>
    [McpServerTool(Name = CatalogName, ReadOnly = true, Destructive = false)]
    [Description("Lists registered workspace repositories and their active provider pull requests without retaining reviews.")]
    public Task<CallToolResult> ListCatalogAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Query], async () =>
            new RepositoryPullRequestCatalogResponse(await catalog.ListAsync(workspaceId, cancellationToken)));

    /// <summary>
    /// Lists the pull requests retained for review in a workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace whose retained reviews are requested.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>The retained review identities, or an error result.</returns>
    [McpServerTool(Name = ListName, ReadOnly = true, Destructive = false)]
    [Description("Lists retained pull request review identities in the selected workspace.")]
    public Task<CallToolResult> ListReviewsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Query], async () =>
            new RetainedPullRequestReviewsResponse(await reviews.ListAsync(workspaceId, cancellationToken)));

    /// <summary>
    /// Retains a provider pull request for review.
    /// </summary>
    /// <param name="workspaceId">The selected workspace.</param>
    /// <param name="repositoryId">The registered repository being reviewed.</param>
    /// <param name="identity">The provider repository and pull request reference.</param>
    /// <param name="cancellationToken">Cancels admission, provider reads and retention.</param>
    /// <returns>The provider summary, marked local, or an error result.</returns>
    [McpServerTool(Name = ReviewName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Retains the selected provider pull request for review in Reviews.")]
    public Task<CallToolResult> ReviewAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Register], () => reviews.ReviewAsync(workspaceId, repositoryId, identity, cancellationToken));

    /// <summary>
    /// Reads the provider evidence of a pull request that is retained for review.
    /// </summary>
    /// <param name="workspaceId">The workspace owning the retained review.</param>
    /// <param name="repositoryId">The registered repository.</param>
    /// <param name="identity">The retained provider identity.</param>
    /// <param name="cancellationToken">Cancels catalog, storage and provider reads.</param>
    /// <returns>The repository and the current provider evidence, or an error result.</returns>
    [McpServerTool(Name = DetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads provider evidence for a pull request already retained for review.")]
    public Task<CallToolResult> ReadDetailAsync(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.Read], () => reviews.DetailAsync(workspaceId, repositoryId, identity, cancellationToken));
}
