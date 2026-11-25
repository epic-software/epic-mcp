using Epic.Connectors.GitHub.Issues.Dtos;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.Issues;

namespace Epic.Connectors.GitHub.Issues;

/// <summary>
/// Describes a repository that GitHub returned as the place of an issue: its identity, its readers and
/// whether it takes issues.
/// </summary>
internal static class IssueTargetMapping
{
    private const string PublicVisibility = "public";
    private const string PrivateVisibility = "private";
    private const string InternalVisibility = "internal";

    /// <summary>
    /// Rejects an answer that leaves the identity, the readers or the web address of the repository unclear.
    /// </summary>
    internal static IssueTargetDto Map(IssueRepositoryDto repository)
    {
        if (repository.Id <= 0
            || !GitHubRepositoryAddress.IsValidSegment(repository.Owner.Login)
            || !IsGitHubPage(repository.HtmlUrl)
            || repository.HtmlUrl.AbsolutePath.Trim('/').Split('/') is not [var owner, var name]
            || !string.Equals(owner, repository.Owner.Login, StringComparison.OrdinalIgnoreCase)
            || !GitHubRepositoryAddress.IsValidSegment(name)
            || ReadVisibility(repository) is not { } visibility)
        {
            throw GitHubFailure.InvalidResponse();
        }

        return new IssueTargetDto(
            Repository: PullRequestSnapshotMapping.MapRepository(new RepositoryDto(repository.Id, repository.Owner)),
            Visibility: visibility,
            AcceptsIssues: repository.HasIssues && !repository.Archived,
            WebUrl: repository.HtmlUrl);
    }

    /// <summary>
    /// Tells whether an address is a page on github.com, which is the only kind of link the connector hands out.
    /// </summary>
    internal static bool IsGitHubPage(Uri address) =>
        address.IsAbsoluteUri
        && address.Scheme == Uri.UriSchemeHttps
        && address.Host == GitHubRepositoryAddress.Host
        && address.IsDefaultPort && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0;

    /// <summary>
    /// Reads the visibility from both fields GitHub reports it in. An unknown word, or two fields that
    /// contradict each other, give no visibility. In particular, private=true does not rule out Internal.
    /// </summary>
    private static RepositoryVisibility? ReadVisibility(IssueRepositoryDto repository) =>
        (repository.Visibility, repository.Private) switch
        {
            (PrivateVisibility, true) => RepositoryVisibility.Private,
            (PublicVisibility, false) => RepositoryVisibility.Public,
            (InternalVisibility, true) => RepositoryVisibility.Internal,
            _ => null
        };
}
