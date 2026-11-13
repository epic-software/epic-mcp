using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Resolves source annotations against the provider change identity that survives later iterations.
/// </summary>
internal static class AdoCommentAnchorReader
{
    /// <summary>
    /// Rejects stale or unrelated coordinates before a comment write can be dispatched.
    /// </summary>
    internal static async Task<GitPullRequestCommentThreadContext> ReadAsync(
        GitHttpClient git,
        AdoRepositoryAddress address,
        int pullRequestNumber,
        GitPullRequest pullRequest,
        CommentAnchorDto anchor,
        CancellationToken cancellationToken)
    {
        if (pullRequest.LastMergeSourceCommit?.CommitId != anchor.SourceRevision)
        {
            throw CreateStaleRevisionException();
        }

        List<GitPullRequestIteration> iterations = await git.GetPullRequestIterationsAsync(
            address.Project, address.Repository, pullRequestNumber, cancellationToken: cancellationToken).ConfigureAwait(false);
        GitPullRequestIteration? iteration = iterations?.OrderByDescending(candidate => candidate.Id).FirstOrDefault();
        if (iteration?.SourceRefCommit?.CommitId != anchor.SourceRevision)
        {
            throw CreateStaleRevisionException();
        }

        if (iteration.Id is not > 0 or > short.MaxValue)
        {
            throw AdoPullRequestFailure.InvalidResponse();
        }

        int changeTrackingId = await ReadChangeTrackingIdAsync(
            git, address, pullRequestNumber, iteration.Id.Value, "/" + anchor.Path, cancellationToken).ConfigureAwait(false);
        return new GitPullRequestCommentThreadContext
        {
            ChangeTrackingId = changeTrackingId,
            IterationContext = new()
            {
                FirstComparingIteration = 0,
                SecondComparingIteration = checked((short)iteration.Id.Value)
            }
        };
    }

    private static async Task<int> ReadChangeTrackingIdAsync(
        GitHttpClient git,
        AdoRepositoryAddress address,
        int pullRequestNumber,
        int iterationId,
        string filePath,
        CancellationToken cancellationToken)
    {
        int? top = null;
        int? skip = null;
        int? changeTrackingId = null;
        do
        {
            GitPullRequestIterationChanges page = await git.GetPullRequestIterationChangesAsync(
                address.Project, address.Repository, pullRequestNumber, iterationId, top, skip,
                compareTo: 0, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (page?.ChangeEntries is null)
            {
                throw AdoPullRequestFailure.InvalidResponse();
            }

            foreach (GitPullRequestChange? change in page.ChangeEntries)
            {
                if (change is null)
                {
                    throw AdoPullRequestFailure.InvalidResponse();
                }

                if (change.Item is { IsFolder: false } item && item.Path == filePath)
                {
                    if (changeTrackingId is not null || change.ChangeTrackingId <= 0)
                    {
                        throw AdoPullRequestFailure.InvalidResponse();
                    }

                    if ((change.ChangeType & VersionControlChangeType.Delete) != 0)
                    {
                        throw CreateInvalidAnchorException();
                    }

                    changeTrackingId = change.ChangeTrackingId;
                }
            }

            if (page.NextTop > 0 && page.NextSkip <= (skip ?? 0))
            {
                throw AdoPullRequestFailure.InvalidResponse();
            }

            top = page.NextTop;
            skip = page.NextSkip;
        }
        while (top > 0);

        return changeTrackingId ?? throw CreateInvalidAnchorException();
    }

    private static PullRequestAccessException CreateInvalidAnchorException() =>
        new("The source file is not part of this Azure DevOps pull request iteration.", PullRequestFailureKind.Validation);

    private static PullRequestAccessException CreateStaleRevisionException() =>
        new("The Azure DevOps source revision changed. Reload before commenting.", PullRequestFailureKind.StaleRevision);
}
