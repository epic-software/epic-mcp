using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Browses provider facts without retaining pull requests as local reviews.
/// </summary>
public sealed class RepositoryPullRequests(IWorkspaceCatalogQueryService catalog, IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
{
    /// <summary>
    /// Keeps provider failures local to one repository while allowing cancellation to propagate.
    /// </summary>
    /// <param name="workspaceId">The selected workspace in the published catalog organization scope.</param>
    /// <param name="cancellationToken">Forwarded to catalog, origin and provider reads.</param>
    /// <returns>One entry per registered checkout, including its provider failure when access is unavailable.</returns>
    public async Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var result = new List<RepositoryPullRequestCatalog>();
        foreach (RepositoryCheckout checkout in catalog.ListRepositories(workspaceId, WorkspaceCatalogScope.OrganizationId, cancellationToken))
        {
            try
            {
                var origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
                IReadOnlyList<PullRequestPreviewDto> pulls = await pullRequests.ListActiveAsync(origin, cancellationToken);
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId, pulls.Select(preview =>
                    {
                        PullRequestSnapshotDto pull = preview.Observation;
                        return new PullRequestSummary(pull.Identity, pull.Number, pull.ExternalReference, pull.Title,
                            pull.CreatedBy, preview.Description, pull.Status, pull.IsDraft,
                            pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, false);
                    }).ToArray(), null));
            }
            catch (PullRequestAccessException error)
            {
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId, [], error.Message));
            }
        }
        return result.ToArray();
    }
}
