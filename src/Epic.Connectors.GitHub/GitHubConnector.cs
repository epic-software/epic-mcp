using Epic.Connectors.GitHub.Comments;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.Repositories;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.GitHub;

/// <summary>
/// Gives Reviews its pull request, comment and repository services for github.com.
/// </summary>
/// <remarks>
/// This is the only place where the connector is put together: one transport, shared by every service. A
/// connector holds no mutable state and is safe to use from any thread; create one per HTTP client and keep it.
/// </remarks>
public sealed class GitHubConnector
{
    private const string DefaultMissingTokenMessage = "No GitHub token is configured.";

    private GitHubConnector(IPullRequestQueryService pullRequests, IPullRequestCommentService comments, IRepositoryService repositories)
    {
        PullRequests = pullRequests;
        Comments = comments;
        Repositories = repositories;
    }

    /// <summary>
    /// Gets the service that lists and reads pull requests and their evidence.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IPullRequestQueryService PullRequests { get; }

    /// <summary>
    /// Gets the service that posts, answers, edits and deletes pull request comments.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IPullRequestCommentService Comments { get; }

    /// <summary>
    /// Gets the service that discovers the repositories of one account.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IRepositoryService Repositories { get; }

    /// <summary>
    /// Builds a connector on an HTTP client that the caller owns.
    /// </summary>
    /// <param name="httpClient">
    /// The client for every request. It must not follow redirects. Its timeout bounds each operation as a whole,
    /// including repeated reads and the response body. The connector never disposes it.
    /// </param>
    /// <param name="readToken">
    /// Returns the access token, or <see langword="null"/> when none is configured. It is called once for
    /// every operation, and only after the origin and the arguments of that operation were validated.
    /// </param>
    /// <param name="missingTokenMessage">
    /// The instruction shown when no token is configured. The host knows where its token comes from; when
    /// <see langword="null"/>, a neutral sentence is used.
    /// </param>
    /// <param name="clock">
    /// The clock for observation times and waits. When <see langword="null"/>, the system clock is used.
    /// </param>
    /// <returns>A connector whose services share one transport.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="httpClient"/> or <paramref name="readToken"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="missingTokenMessage"/> is empty or white space.</exception>
    public static GitHubConnector Create(HttpClient httpClient, Func<string?> readToken, string? missingTokenMessage = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(readToken);
        if (missingTokenMessage is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(missingTokenMessage);
        }

        TimeProvider time = clock ?? TimeProvider.System;
        var connection = new GitHubApiConnection(httpClient, readToken, missingTokenMessage ?? DefaultMissingTokenMessage, time);
        var lookup = new PullRequestLookup(connection);
        var evidenceReader = new PullRequestEvidenceReader(
            connection, new PullRequestCommitReader(connection), new PullRequestReviewReader(connection));

        return new GitHubConnector(
            new GitHubPullRequestQueryService(connection, lookup, evidenceReader, time),
            new GitHubPullRequestCommentService(connection, lookup),
            new RepositoryService(connection));
    }

    /// <summary>
    /// Tells whether a Git origin names a repository on github.com, without reading credentials.
    /// </summary>
    /// <param name="origin">The Git origin of a checkout. May be <see langword="null"/> or empty.</param>
    /// <returns>
    /// <see langword="true"/> when <see cref="GitHubRepositoryAddress.TryParse"/> accepts the origin; otherwise
    /// <see langword="false"/>.
    /// </returns>
    public static bool Supports(string? origin) => GitHubRepositoryAddress.TryParse(origin, out _);
}
