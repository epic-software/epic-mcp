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
public readonly record struct GitHubRoute(string Path, string Template)
{
    /// <summary>
    /// Gets the repository the route lies in, which decides whose credential a Reviews call is sent with.
    /// </summary>
    /// <value>The repository, or <see langword="null"/> for a route that was not built for one.</value>
    internal GitHubRepositoryAddress? RepositoryAddress { get; init; }
}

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
    public static GitHubRoute RepositoryRoot(GitHubRepositoryAddress address) => In(address, string.Empty, string.Empty);

    /// <summary>
    /// Addresses the issues of a repository, where a new issue is opened.
    /// </summary>
    internal static GitHubRoute Issues(GitHubRepositoryAddress address) => In(address,
        "/issues",
        "/issues");

    internal static GitHubRoute OpenPullRequests(GitHubRepositoryAddress address) => In(address,
        "/pulls?state=open&sort=created&direction=desc",
        "/pulls");

    internal static GitHubRoute PullRequest(GitHubRepositoryAddress address, int number) => In(address,
        $"/pulls/{Text(number)}",
        "/pulls/{number}");

    internal static GitHubRoute PullRequestCommits(GitHubRepositoryAddress address, int number) => In(address,
        $"/pulls/{Text(number)}/commits",
        "/pulls/{number}/commits");

    internal static GitHubRoute PullRequestFiles(GitHubRepositoryAddress address, int number) => In(address,
        $"/pulls/{Text(number)}/files",
        "/pulls/{number}/files");

    internal static GitHubRoute PullRequestReviews(GitHubRepositoryAddress address, int number) => In(address,
        $"/pulls/{Text(number)}/reviews",
        "/pulls/{number}/reviews");

    /// <summary>
    /// Addresses the comments on source lines of one pull request.
    /// </summary>
    internal static GitHubRoute ReviewComments(GitHubRepositoryAddress address, int number) => In(address,
        $"/pulls/{Text(number)}/comments",
        "/pulls/{number}/comments");

    internal static GitHubRoute ReviewCommentReplies(GitHubRepositoryAddress address, int number, string threadId) => In(address,
        $"/pulls/{Text(number)}/comments/{threadId}/replies",
        "/pulls/{number}/comments/{comment}/replies");

    internal static GitHubRoute ReviewComment(GitHubRepositoryAddress address, string commentId) => In(address,
        $"/pulls/comments/{commentId}",
        "/pulls/comments/{comment}");

    /// <summary>
    /// Addresses the pull request as an issue, the parent of its general comments.
    /// </summary>
    internal static GitHubRoute Issue(GitHubRepositoryAddress address, int number) => In(address,
        $"/issues/{Text(number)}",
        "/issues/{number}");

    internal static GitHubRoute IssueComments(GitHubRepositoryAddress address, int number) => In(address,
        $"/issues/{Text(number)}/comments",
        "/issues/{number}/comments");

    internal static GitHubRoute IssueComment(GitHubRepositoryAddress address, string commentId) => In(address,
        $"/issues/comments/{commentId}",
        "/issues/comments/{comment}");

    internal static GitHubRoute BranchRules(GitHubRepositoryAddress address, string branch) => In(address,
        $"/rules/branches/{Uri.EscapeDataString(branch)}",
        "/rules/branches/{branch}");

    /// <summary>
    /// Pins both ends of a comparison to revisions, so a moving branch cannot change its result.
    /// </summary>
    internal static GitHubRoute Comparison(GitHubRepositoryAddress address, string baseRevision, string headOwner, string headRevision) => In(address,
        $"/compare/{Uri.EscapeDataString(baseRevision)}...{Uri.EscapeDataString($"{headOwner}:{headRevision}")}",
        "/compare/{base}...{head}");

    /// <summary>
    /// Gives the absolute address that GitHub itself reports for a resource.
    /// </summary>
    /// <param name="route">A route of this class.</param>
    /// <returns>The address of the route on the GitHub API origin.</returns>
    public static string Absolute(GitHubRoute route) => new Uri(Endpoint, route.Path).AbsoluteUri;

    /// <summary>
    /// Builds a route inside a repository and keeps that repository with it, so the credential of a call is
    /// always the one of the repository its address names.
    /// </summary>
    private static GitHubRoute In(GitHubRepositoryAddress address, string relative, string template) =>
        new($"repos/{Uri.EscapeDataString(address.Owner)}/{Uri.EscapeDataString(address.Repository)}{relative}", Repository + template)
        {
            RepositoryAddress = address
        };

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);
}
