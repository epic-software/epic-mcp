using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts.PullRequests;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Exposes the pull requests a workspace retains for review as a resource template, so a person can attach them as context.
/// </summary>
/// <remarks>An instance serves one read. The read demands the same capability as the <c>reviews_list</c> tool.</remarks>
/// <param name="reviews">The pull request review use cases.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
[McpServerResourceType]
internal sealed class PullRequestReviewResources(IPullRequestReviewService reviews, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// The name of the resource template that lists the retained reviews of one workspace.
    /// </summary>
    internal const string RetainedName = "reviews_retained";

    /// <summary>
    /// Serializes the retained reviews of one workspace with the JSON the <c>reviews_list</c> tool returns.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose retained reviews are listed, from workspace_catalog.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>Camel-case JSON with the retained review identities, qualified by repository.</returns>
    /// <exception cref="ModelContextProtocol.McpException">The caller lacks the capability or storage failed.</exception>
    [McpServerResource(Name = RetainedName, Title = "Retained pull request reviews", UriTemplate = "reviews://workspaces/{workspaceId}/retained",
        MimeType = "application/json")]
    [Description("The pull requests a workspace retains for review, by repository ID and provider identity: the same JSON reviews_list returns. " +
        "Replace {workspaceId} with a workspace ID from workspace_catalog.")]
    public async ValueTask<string> RetainedAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        RetainedPullRequestReviewsResponse retained = await ReviewsToolPolicy.ReadResourceAsync(authorization, ReviewsActions.Query, async () =>
            new RetainedPullRequestReviewsResponse(await reviews.ListAsync(workspaceId, cancellationToken)));
        return JsonSerializer.Serialize(retained, ModuleContract.Json);
    }
}
