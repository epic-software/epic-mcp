using System.Globalization;

namespace Epic.Connectors.GitHub.Transport;

/// <summary>
/// Pairs the address of one request with the template that names it in diagnostics.
/// </summary>
/// <param name="Path">
/// The address of the request with its values: relative to the GitHub API origin, or an absolute address on
/// that origin.
/// </param>
/// <param name="Template">The same route without its values. It names no owner, repository or number.</param>
public readonly record struct GitHubRoute(string Path, string Template);

/// <summary>
/// Builds every GitHub API address the connector requests, in one place and with invariant formatting.
/// </summary>
public static class GitHubRoutes
{
    private const string Repository = "repos/{owner}/{repo}";

    /// <summary>
    /// Gets the one origin that requests and credentials are sent to.
    /// </summary>
    internal static Uri Endpoint { get; } = new("https://api.github.com/");

    internal static GitHubRoute GraphQl { get; } = new("graphql", "graphql");

    /// <summary>
    /// Addresses the repository itself: its identity, its visibility and whether it takes issues.
    /// </summary>
    /// <param name="address">The owner and the name of the repository. Both are escaped.</param>
    /// <returns>The route <c>repos/{owner}/{repo}</c> for that repository.</returns>
    public static GitHubRoute RepositoryRoot(GitHubRepositoryAddress address) => new(RepositoryPath(address), Repository);

    /// <summary>
    /// Addresses the issues of a repository, where a new issue is opened.
    /// </summary>
    internal static GitHubRoute Issues(GitHubRepositoryAddress address) => new(
        $"{RepositoryPath(address)}/issues",
        Repository + "/issues");

    internal static GitHubRoute OpenPullRequests(GitHubRepositoryAddress address) => new(
        $"{RepositoryPath(address)}/pulls?state=open&sort=created&direction=desc",
        Repository + "/pulls");

    internal static GitHubRoute PullRequest(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}",
        Repository + "/pulls/{number}");

    internal static GitHubRoute PullRequestCommits(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}/commits",
        Repository + "/pulls/{number}/commits");

    internal static GitHubRoute PullRequestFiles(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}/files",
        Repository + "/pulls/{number}/files");

    internal static GitHubRoute PullRequestReviews(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}/reviews",
        Repository + "/pulls/{number}/reviews");

    /// <summary>
    /// Addresses the comments on source lines of one pull request.
    /// </summary>
    internal static GitHubRoute ReviewComments(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}/comments",
        Repository + "/pulls/{number}/comments");

    internal static GitHubRoute ReviewCommentReplies(GitHubRepositoryAddress address, int number, string threadId) => new(
        $"{RepositoryPath(address)}/pulls/{Text(number)}/comments/{threadId}/replies",
        Repository + "/pulls/{number}/comments/{comment}/replies");

    internal static GitHubRoute ReviewComment(GitHubRepositoryAddress address, string commentId) => new(
        $"{RepositoryPath(address)}/pulls/comments/{commentId}",
        Repository + "/pulls/comments/{comment}");

    /// <summary>
    /// Addresses the pull request as an issue, the parent of its general comments.
    /// </summary>
    internal static GitHubRoute Issue(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/issues/{Text(number)}",
        Repository + "/issues/{number}");

    internal static GitHubRoute IssueComments(GitHubRepositoryAddress address, int number) => new(
        $"{RepositoryPath(address)}/issues/{Text(number)}/comments",
        Repository + "/issues/{number}/comments");

    internal static GitHubRoute IssueComment(GitHubRepositoryAddress address, string commentId) => new(
        $"{RepositoryPath(address)}/issues/comments/{commentId}",
        Repository + "/issues/comments/{comment}");

    internal static GitHubRoute BranchRules(GitHubRepositoryAddress address, string branch) => new(
        $"{RepositoryPath(address)}/rules/branches/{Uri.EscapeDataString(branch)}",
        Repository + "/rules/branches/{branch}");

    /// <summary>
    /// Pins both ends of a comparison to revisions, so a moving branch cannot change its result.
    /// </summary>
    internal static GitHubRoute Comparison(GitHubRepositoryAddress address, string baseRevision, string headOwner, string headRevision) => new(
        $"{RepositoryPath(address)}/compare/{Uri.EscapeDataString(baseRevision)}...{Uri.EscapeDataString($"{headOwner}:{headRevision}")}",
        Repository + "/compare/{base}...{head}");

    /// <summary>
    /// Gives the absolute address that GitHub itself reports for a resource.
    /// </summary>
    /// <param name="route">A route of this class.</param>
    /// <returns>The address of the route on the GitHub API origin.</returns>
    public static string Absolute(GitHubRoute route) => new Uri(Endpoint, route.Path).AbsoluteUri;

    private static string RepositoryPath(GitHubRepositoryAddress address) =>
        $"repos/{Uri.EscapeDataString(address.Owner)}/{Uri.EscapeDataString(address.Repository)}";

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
