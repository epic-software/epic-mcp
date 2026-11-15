using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Resolves the place of a file comment: the latest iteration and the change of the file in it.
/// </summary>
/// <remarks>
/// Azure DevOps keeps a comment on its file across later iterations through the change tracking id of the
/// file. A stale revision and a file that is not part of the iteration are refused here, before a write is
/// sent.
/// </remarks>
internal sealed class AdoCommentAnchorReader
{
    private readonly AdoPullRequestScope _scope;

    /// <summary>
    /// Creates the reader for one admitted pull request.
    /// </summary>
    internal AdoCommentAnchorReader(AdoPullRequestScope scope) => _scope = scope;

    /// <summary>
    /// Resolves an anchor against the pull request as it is now.
    /// </summary>
    /// <param name="pullRequest">The pull request that was just read.</param>
    /// <param name="anchor">The revision, file and lines the comment is about.</param>
    /// <returns>The thread context that ties the comment to the file in the latest iteration.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The revision of the anchor is no longer the head (<see cref="PullRequestFailureKind.StaleRevision"/>),
    /// the file is not changed in the iteration or is deleted (<see cref="PullRequestFailureKind.Validation"/>),
    /// or an answer is malformed (<see cref="PullRequestFailureKind.InvalidResponse"/>).
    /// </exception>
    internal async Task<GitPullRequestCommentThreadContext> ReadAsync(AdoPullRequest pullRequest, CommentAnchorDto anchor)
    {
        if (pullRequest.SourceCommit != anchor.SourceRevision)
        {
            throw StaleRevision();
        }

        GitPullRequestIteration? iteration = await _scope.ReadLatestIterationAsync().ConfigureAwait(false);
        if (iteration?.SourceRefCommit?.CommitId != anchor.SourceRevision)
        {
            throw StaleRevision();
        }

        if (iteration.Id is not { } iterationId || iterationId is <= 0 or > short.MaxValue)
        {
            throw AdoFailure.InvalidResponse();
        }

        int changeTrackingId = await ReadChangeTrackingIdAsync(iterationId, "/" + anchor.Path).ConfigureAwait(false);
        return new GitPullRequestCommentThreadContext
        {
            ChangeTrackingId = changeTrackingId,
            IterationContext = new()
            {
                FirstComparingIteration = 0,
                SecondComparingIteration = (short)iterationId
            }
        };
    }

    private async Task<int> ReadChangeTrackingIdAsync(int iterationId, string filePath)
    {
        int? changeTrackingId = null;
        await foreach (GitPullRequestChange change in _scope.ReadIterationChangesAsync(iterationId).ConfigureAwait(false))
        {
            if (change.Item is not { IsFolder: false } item || item.Path != filePath)
            {
                continue;
            }

            // The same file twice, or a file without a tracking id, cannot be anchored reliably.
            if (changeTrackingId is not null || change.ChangeTrackingId <= 0)
            {
                throw AdoFailure.InvalidResponse();
            }

            if ((change.ChangeType & VersionControlChangeType.Delete) != 0)
            {
                throw InvalidAnchor();
            }

            changeTrackingId = change.ChangeTrackingId;
        }

        return changeTrackingId ?? throw InvalidAnchor();
    }

    private static PullRequestAccessException InvalidAnchor() =>
        new("The source file is not part of this Azure DevOps pull request iteration.", PullRequestFailureKind.Validation);

    private static PullRequestAccessException StaleRevision() =>
        new("The Azure DevOps source revision changed. Reload before commenting.", PullRequestFailureKind.StaleRevision);
}
