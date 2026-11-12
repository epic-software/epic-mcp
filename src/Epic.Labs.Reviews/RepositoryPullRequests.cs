using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using Epic.Labs.Reviews.Contracts;
using Epic.Labs.Workspace.Contracts;

namespace Epic.Labs.Reviews;

/// <summary>
/// Browses provider facts without retaining pull requests as local reviews.
/// </summary>
internal sealed class RepositoryPullRequests(IWorkspaceCatalog catalog, IGitOriginQueryService origins, IPullRequestQueryService pullRequests)
{
    /// <summary>
    /// Keeps provider failures local to one repository while allowing cancellation to propagate.
    /// </summary>
    internal async Task<RepositoryPullRequestCatalog[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        var result = new List<RepositoryPullRequestCatalog>();
        foreach (var checkout in catalog.ListRepositories(workspaceId, InstallationDefaults.OrganizationId, cancellationToken))
        {
            try
            {
                var origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
                var pulls = await pullRequests.ListActiveAsync(origin, cancellationToken);
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId.ToString("D"), pulls.Select(preview =>
                    {
                        var pull = preview.Observation;
                        return new PullRequestSummary(pull.Identity, pull.Number, pull.ExternalReference, pull.Title,
                            pull.CreatedBy, preview.Description, pull.Status, pull.IsDraft,
                            pull.WebUrl?.AbsoluteUri, pull.ObservedAtUtc, false);
                    }).ToArray(), null));
            }
            catch (PullRequestAccessException error)
            {
                result.Add(new(checkout.WorkspaceName, checkout.RepositoryName, checkout.ShortName,
                    checkout.CheckoutPath, checkout.RepositoryId.ToString("D"), [], error.Message));
            }
        }
        return result.ToArray();
    }
}

/// <summary>
/// Keeps unavailable lists distinct from empty repositories.
/// </summary>
internal sealed record RepositoryPullRequestCatalog(string WorkspaceName, string RepositoryName, string? ShortName,
    string? CheckoutPath, string RepositoryId, PullRequestSummary[] PullRequests, string? LoadError);
