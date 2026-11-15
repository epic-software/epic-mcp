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
/// Exposes Reviews-owned operations independently of an app host.
/// </summary>
internal sealed class PullRequestReviewTools(PullRequestReviews reviews, RepositoryPullRequests catalog, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Advertises review tools even without a selected app host.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } = [
        new("tool", "reviews_catalog"), new("tool", "reviews_list"), new("tool", "reviews_pull_request_review"), new("tool", "reviews_pull_request_detail")];

    /// <summary>
    /// Attaches the Workspace app only when that module is selected.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string? resourceUri)
    {
        var methods = new[] { nameof(Catalog), nameof(List), nameof(Review), nameof(Detail) };
        server.WithTools(methods.Select(method =>
        {
            var tool = McpServerTool.Create(typeof(PullRequestReviewTools).GetMethod(method)!,
                context => ActivatorUtilities.CreateInstance<PullRequestReviewTools>(context.Services!));
            if (resourceUri is not null)
            {
#pragma warning disable MCPEXP003 // The optional Workspace app uses the existing module integration contract.
                McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App] });
#pragma warning restore MCPEXP003
            }
            return tool;
        }));
    }

    /// <summary>
    /// Scopes provider browsing to repositories registered for this installation.
    /// </summary>
    [McpServerTool(Name = "reviews_catalog", ReadOnly = true, Destructive = false)]
    [Description("Lists registered workspace repositories and their active provider pull requests without retaining reviews.")]
    public Task<CallToolResult> Catalog(Guid workspaceId, CancellationToken cancellationToken) =>
        Run(ReviewsActions.Query, async () => new { repositories = await catalog.ListAsync(workspaceId, cancellationToken) });

    /// <summary>
    /// Checks read permission before accessing retained membership.
    /// </summary>
    [McpServerTool(Name = "reviews_list", ReadOnly = true, Destructive = false)]
    [Description("Lists retained pull request review identities in the selected workspace.")]
    public Task<CallToolResult> List(Guid workspaceId, CancellationToken cancellationToken) =>
        Run(ReviewsActions.Query, async () => new { reviews = await reviews.ListAsync(workspaceId, cancellationToken) });

    /// <summary>
    /// Checks write permission before provider access or storage.
    /// </summary>
    [McpServerTool(Name = "reviews_pull_request_review", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Retains the selected provider pull request for review in Reviews.")]
    public Task<CallToolResult> Review(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Run(ReviewsActions.Register, () => reviews.ReviewAsync(workspaceId, repositoryId, identity, cancellationToken));

    /// <summary>
    /// Checks read permission before retrieving review evidence.
    /// </summary>
    [McpServerTool(Name = "reviews_pull_request_detail", ReadOnly = true, Destructive = false)]
    [Description("Reads provider evidence for a pull request already retained for review.")]
    public Task<CallToolResult> Detail(Guid workspaceId, Guid repositoryId, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Run(ReviewsActions.Read, () => reviews.DetailAsync(workspaceId, repositoryId, identity, cancellationToken));

    private Task<CallToolResult> Run<T>(string permission, Func<Task<T>> action) =>
        ReviewsToolEnvelope.Instance.RunAsync(authorization, permission, async () => ToolResults.Ok(await action())).AsTask();
}
