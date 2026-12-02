using System.Net;
using Epic.Connectors.GitHub.Comments;
using Epic.Connectors.GitHub.Issues;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.Repositories;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;

namespace Epic.Connectors.GitHub;

/// <summary>
/// Gives Reviews its pull request, comment, repository and issue services for github.com.
/// </summary>
/// <remarks>
/// This is the only place where the connector is put together: one transport, shared by every service. A
/// connector holds no mutable state and is safe to use from any thread; create one per HTTP client and keep it.
/// </remarks>
public sealed class GitHubConnector
{
    /// <summary>
    /// The name of the activity source that reports each GitHub operation: method, route template, status code
    /// and how it failed. It never reports an address, a body or a credential.
    /// </summary>
    public const string ActivitySourceName = GitHubDiagnostics.SourceName;

    private const string DefaultMissingTokenMessage = "No GitHub token is configured.";

    private GitHubConnector(
        IPullRequestQueryService pullRequests,
        IPullRequestCommentService comments,
        IRepositoryService repositories,
        IRepositoryIssueService issues)
    {
        PullRequests = pullRequests;
        Comments = comments;
        Repositories = repositories;
        Issues = issues;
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
    /// Gets the service that opens an issue in a repository after checking its identity and its visibility.
    /// </summary>
    /// <value>Never <see langword="null"/>.</value>
    public IRepositoryIssueService Issues { get; }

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
        var rest = new GitHubRestClient(connection);
        var graphQl = new GitHubGraphQlClient(connection);
        var lookup = new PullRequestLookup(rest);
        var evidenceReader = new PullRequestEvidenceReader(
            rest, new PullRequestCommitReader(rest), new PullRequestReviewReader(graphQl), new BranchRulesReader(rest));

        return new GitHubConnector(
            new GitHubPullRequestQueryService(rest, lookup, evidenceReader, time),
            new GitHubPullRequestCommentService(rest, lookup),
            new GitHubRepositoryService(graphQl),
            new GitHubIssueService(rest));
    }

    /// <summary>
    /// Creates the HTTP handler the connector needs: no redirects, no cookies, compressed responses and
    /// connections that are renewed.
    /// </summary>
    /// <remarks>
    /// Build one <see cref="HttpClient"/> on this handler and keep it for the lifetime of the host. A long-lived
    /// client on a handler with a pooled connection lifetime is the documented alternative to
    /// <c>IHttpClientFactory</c>: connections are replaced, so DNS changes are picked up, and the connector
    /// needs no hosting package. Redirects stay off because a redirect would carry the request to an address the
    /// connector did not check.
    /// </remarks>
    /// <returns>A new handler that the caller owns and may adjust before the first request.</returns>
    public static SocketsHttpHandler CreateHttpHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    };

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
