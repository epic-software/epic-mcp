using Epic.Connectors.Ado.Transport;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Lists the active pull requests of one repository.
/// </summary>
internal sealed class AdoPullRequestListReader
{
    private const int PageSize = 100;

    private readonly GitHttpClient _git;
    private readonly AdoRepositoryAddress _address;

    /// <summary>
    /// Creates the reader for one repository on one open connection.
    /// </summary>
    internal AdoPullRequestListReader(GitHttpClient git, AdoRepositoryAddress address)
    {
        _git = git;
        _address = address;
    }

    /// <summary>
    /// Reads every active pull request, page by page.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read on behalf of the caller.</param>
    /// <returns>The pull requests, the highest number first.</returns>
    /// <exception cref="Epic.Reviews.Contracts.PullRequests.PullRequestAccessException">An answer is malformed.</exception>
    internal async Task<IReadOnlyList<AdoPullRequest>> ReadActiveAsync(CancellationToken cancellationToken)
    {
        var criteria = new GitPullRequestSearchCriteria { Status = PullRequestStatus.Active };
        var result = new List<AdoPullRequest>();
        List<GitPullRequest> page;
        do
        {
            page = await _git.GetPullRequestsAsync(
                _address.Project, _address.Repository, criteria, skip: result.Count, top: PageSize,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (page is null)
            {
                throw AdoFailure.InvalidResponse();
            }

            result.AddRange(page.Select(AdoPullRequest.From));
        }
        while (page.Count == PageSize);

        return result.OrderByDescending(pullRequest => pullRequest.Number).ToArray();
    }
}
