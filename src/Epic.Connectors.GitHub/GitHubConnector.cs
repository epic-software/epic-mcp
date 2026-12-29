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
using Epic.Workspace.Contracts;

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
    /// Composes Reviews adapters over the transport and credential policy supplied by Workspace.
    /// </summary>
    /// <param name="transport">
    /// Sends every request. It follows no redirect and bounds each operation as a whole, including repeated
    /// reads and the response body. The connector never disposes it.
    /// </param>
    /// <param name="credentials">
    /// Issues the credential of every request through <see cref="IProviderCredentials.ForOriginAsync"/>, for
    /// the repository the request addresses and what it does there. It is asked only after the origin and the
    /// arguments of an operation were validated. A source that answers from its host token sends every
    /// request with that token; a host may issue a different credential per repository. The repository is
    /// named as <c>https://github.com/owner/repository</c> in lower case, and the discovery of an account's
    /// repositories names the account as <c>https://github.com/owner</c>. A credential the source refuses to
    /// issue fails the operation with <see cref="PullRequestAccessException"/>, and the source learns through
    /// <see cref="IProviderCredentials.Refused"/> when GitHub refuses one it issued.
    /// </param>
    /// <param name="missingTokenMessage">
    /// The instruction shown when no token is configured. The host knows where its token comes from; when
    /// <see langword="null"/>, the message names the host setting that the credential reports.
    /// </param>
    /// <param name="clock">
    /// The clock for observation times and waits. When <see langword="null"/>, the system clock is used.
    /// </param>
    /// <returns>A connector whose services share one transport.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="transport"/> or <paramref name="credentials"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="missingTokenMessage"/> is empty or white space.</exception>
    public static GitHubConnector Create(GitHubTransport transport, IProviderCredentials credentials,
        string? missingTokenMessage = null, TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        ArgumentNullException.ThrowIfNull(credentials);
        if (missingTokenMessage is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(missingTokenMessage);
        }

        TimeProvider time = clock ?? TimeProvider.System;
        var connection = new GitHubApiConnection(transport, credentials, missingTokenMessage, time);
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
    /// Tells whether a Git origin names a repository on github.com, without reading credentials.
    /// </summary>
    /// <param name="origin">The Git origin of a checkout. May be <see langword="null"/> or empty.</param>
    /// <returns>
    /// <see langword="true"/> when <see cref="GitHubRepositoryAddress.TryParse"/> accepts the origin; otherwise
    /// <see langword="false"/>.
    /// </returns>
    public static bool Supports(string? origin) => GitHubRepositoryAddress.TryParse(origin, out _);
}
