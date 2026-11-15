using System.Runtime.CompilerServices;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// One admitted pull request on one open connection: everything an operation needs to read or write it.
/// </summary>
/// <remarks>
/// A scope lives for one operation and carries that operation's cancellation token, so the readers and writers
/// built on it take only what is specific to them. It is not safe to share between operations.
/// </remarks>
internal sealed class AdoPullRequestScope
{
    /// <summary>
    /// Creates the scope of one operation.
    /// </summary>
    /// <param name="connection">The connection the operation owns, for clients other than Git.</param>
    /// <param name="git">The Git client of that connection.</param>
    /// <param name="address">The repository the origin of the checkout names.</param>
    /// <param name="identity">The pull request the operation is about.</param>
    /// <param name="cancellationToken">Cancels the operation on behalf of the caller.</param>
    internal AdoPullRequestScope(
        IAdoConnection connection,
        GitHttpClient git,
        AdoRepositoryAddress address,
        AdoPullRequestIdentity identity,
        CancellationToken cancellationToken)
    {
        Connection = connection;
        Git = git;
        Address = address;
        Identity = identity;
        CancellationToken = cancellationToken;
    }

    /// <summary>
    /// Gets the connection the operation owns.
    /// </summary>
    internal IAdoConnection Connection { get; }

    /// <summary>
    /// Gets the Git client of the connection.
    /// </summary>
    internal GitHttpClient Git { get; }

    /// <summary>
    /// Gets the repository the origin of the checkout names.
    /// </summary>
    internal AdoRepositoryAddress Address { get; }

    /// <summary>
    /// Gets the pull request the operation is about.
    /// </summary>
    internal AdoPullRequestIdentity Identity { get; }

    /// <summary>
    /// Gets the token that cancels the operation.
    /// </summary>
    internal CancellationToken CancellationToken { get; }

    /// <summary>
    /// Gets the name of the project.
    /// </summary>
    internal string Project => Address.Project;

    /// <summary>
    /// Gets the name of the repository.
    /// </summary>
    internal string Repository => Address.Repository;

    /// <summary>
    /// Gets the number of the pull request.
    /// </summary>
    internal int Number => Identity.Number;

    /// <summary>
    /// Reads the pull request and verifies that Azure DevOps answered with the one that was asked for.
    /// </summary>
    /// <returns>The checked pull request.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The answer is malformed (<see cref="PullRequestFailureKind.InvalidResponse"/>) or names another pull
    /// request or repository (<see cref="PullRequestFailureKind.IdentityMismatch"/>).
    /// </exception>
    internal async Task<AdoPullRequest> ReadPullRequestAsync()
    {
        var pullRequest = AdoPullRequest.From(await Git.GetPullRequestAsync(
            Project, Repository, Number, cancellationToken: CancellationToken).ConfigureAwait(false));
        if (pullRequest.Number != Identity.Number || pullRequest.RepositoryId != Identity.RepositoryId)
        {
            throw new PullRequestAccessException(
                "Azure DevOps returned another pull request or repository.", PullRequestFailureKind.IdentityMismatch);
        }

        return pullRequest;
    }

    /// <summary>
    /// Reads the iteration with the highest number.
    /// </summary>
    /// <returns>The latest iteration, or <see langword="null"/> when the pull request has none.</returns>
    /// <exception cref="PullRequestAccessException">The answer is malformed.</exception>
    internal async Task<GitPullRequestIteration?> ReadLatestIterationAsync()
    {
        List<GitPullRequestIteration> iterations = await Git.GetPullRequestIterationsAsync(
            Project, Repository, Number, cancellationToken: CancellationToken).ConfigureAwait(false);
        if (iterations is null || iterations.Any(iteration => iteration is null))
        {
            throw AdoFailure.InvalidResponse();
        }

        return iterations.OrderByDescending(iteration => iteration.Id).FirstOrDefault();
    }

    /// <summary>
    /// Reads every change entry of one iteration against the target branch, page by page.
    /// </summary>
    /// <param name="iterationId">The number of the iteration.</param>
    /// <returns>The entries in the order Azure DevOps lists them.</returns>
    /// <remarks>
    /// A page without entries, an empty entry and a cursor that does not advance are malformed answers. The last
    /// one would otherwise repeat the same page forever.
    /// </remarks>
    internal IAsyncEnumerable<GitPullRequestChange> ReadIterationChangesAsync(int iterationId) =>
        ReadIterationChangesAsync(iterationId, CancellationToken);

    /// <summary>
    /// Reads one comment thread of the pull request.
    /// </summary>
    /// <param name="threadId">The id of the thread.</param>
    /// <returns>The thread with its comments.</returns>
    /// <exception cref="PullRequestAccessException">The answer is malformed.</exception>
    internal async Task<GitPullRequestCommentThread> ReadThreadAsync(int threadId)
    {
        GitPullRequestCommentThread thread = await Git.GetPullRequestThreadAsync(
            Project, Repository, Number, threadId, cancellationToken: CancellationToken).ConfigureAwait(false);
        return thread?.Comments is null || thread.Comments.Any(comment => comment is null)
            ? throw AdoFailure.InvalidResponse()
            : thread;
    }

    private async IAsyncEnumerable<GitPullRequestChange> ReadIterationChangesAsync(
        int iterationId, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        int? top = null;
        int? skip = null;
        do
        {
            GitPullRequestIterationChanges page = await Git.GetPullRequestIterationChangesAsync(
                Project, Repository, Number, iterationId, top, skip,
                compareTo: 0, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (page?.ChangeEntries is null)
            {
                throw AdoFailure.InvalidResponse();
            }

            foreach (GitPullRequestChange? change in page.ChangeEntries)
            {
                yield return change ?? throw AdoFailure.InvalidResponse();
            }

            if (page.NextTop > 0 && page.NextSkip <= (skip ?? 0))
            {
                throw AdoFailure.InvalidResponse();
            }

            top = page.NextTop;
            skip = page.NextSkip;
        }
        while (top > 0);
    }
}
