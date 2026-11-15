using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// A pull request whose number, base repository, revisions and web address were checked once.
/// </summary>
/// <remarks>
/// Code that receives this type reads the base repository and the revisions without checking them again.
/// </remarks>
internal sealed class VerifiedPullRequest
{
    private VerifiedPullRequest(PullDto source, RepositoryDto baseRepository)
    {
        Source = source;
        BaseRepository = baseRepository;
    }

    /// <summary>
    /// Keeps the provider fields that are mapped but carry no rule of their own.
    /// </summary>
    internal PullDto Source { get; }

    internal RepositoryDto BaseRepository { get; }

    internal int Number => Source.Number;

    internal long RepositoryId => BaseRepository.Id;

    internal string HeadRevision => Source.Head.Sha;

    internal string BaseRevision => Source.Base.Sha;

    internal string BaseBranch => Source.Base.Ref;

    /// <summary>
    /// Rejects a pull request that later code could not identify, compare or link to.
    /// </summary>
    internal static VerifiedPullRequest From(PullDto pullRequest)
    {
        if (pullRequest.Number <= 0
            || pullRequest.Base.Repo is not { Id: > 0 } baseRepository
            || string.IsNullOrWhiteSpace(pullRequest.Head.Sha)
            || string.IsNullOrWhiteSpace(pullRequest.Base.Sha)
            || !pullRequest.HtmlUrl.IsAbsoluteUri
            || pullRequest.HtmlUrl.Scheme != Uri.UriSchemeHttps
            || pullRequest.HtmlUrl.Host != GitHubRepositoryAddress.Host)
        {
            throw GitHubApiConnection.InvalidResponse();
        }

        return new VerifiedPullRequest(pullRequest, baseRepository);
    }
}
