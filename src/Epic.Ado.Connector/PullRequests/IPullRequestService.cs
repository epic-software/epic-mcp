namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Reads pull requests of one Azure DevOps repository.
/// </summary>
public interface IPullRequestService
{
    /// <summary>
    /// Lists every pull request of the repository, regardless of status.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="cancellationToken">Cancels the underlying requests.</param>
    /// <returns>All pull requests, newest first.</returns>
    Task<IReadOnlyList<PullRequestInfo>> ListAsync(string project, string repository, CancellationToken cancellationToken);

    /// <summary>Reads only the selected request's metadata for local review admission.</summary>
    Task<PullRequestInfo> ReadAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken);

    /// <summary>
    /// Retrieves one pull request with its commits, changes, threads and policy evaluations.
    /// </summary>
    /// <param name="project">Project name or id.</param>
    /// <param name="repository">Repository name or id.</param>
    /// <param name="pullRequestNumber">Number of the pull request.</param>
    /// <param name="cancellationToken">Cancels the underlying requests.</param>
    /// <returns>The provider detail, including paged changes and available text diff counts.</returns>
    Task<PullRequestDetail> GetAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken);
}
