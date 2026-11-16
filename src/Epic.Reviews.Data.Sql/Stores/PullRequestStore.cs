using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Retains the latest observation of a pull request under one local identity per catalog repository.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class PullRequestStore(ReviewsDbContext db)
{
    /// <summary>
    /// Lists the pull requests that are retained for review in a set of repositories.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The identity of each retained pull request. Only the identity columns are read.</returns>
    internal Task<List<RetainedPullRequestRow>> ListRetainedForReviewAsync(string[] repositories, CancellationToken cancellationToken) =>
        RetainedForReview(repositories)
            .Select(pullRequest => new RetainedPullRequestRow
            {
                RepositoryId = pullRequest.RepositoryId,
                Provider = pullRequest.Provider,
                ProviderOrganization = pullRequest.ProviderOrganization,
                NativeRepositoryId = pullRequest.NativeRepositoryId,
                ProviderPrKey = pullRequest.ProviderPrKey
            })
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Tells whether one pull request is retained for review in a set of repositories.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository the pull request is retained for.</param>
    /// <param name="identity">The provider identity of the pull request.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>True when that repository is in scope and the pull request is retained for review in it.</returns>
    internal Task<bool> IsRetainedForReviewAsync(
        string[] repositories,
        string repositoryId,
        PullRequestLocatorDto identity,
        CancellationToken cancellationToken)
    {
        ProviderRepositoryDto target = identity.Repository;
        string reference = identity.Reference;
        return RetainedForReview(repositories).AnyAsync(
            pullRequest => pullRequest.RepositoryId == repositoryId
                && pullRequest.ProviderPrKey == reference
                && pullRequest.Provider == target.Provider
                && pullRequest.ProviderOrganization == target.Organization
                && pullRequest.NativeRepositoryId == target.NativeRepositoryId,
            cancellationToken);
    }

    /// <summary>
    /// Reads the pull request a Finding or Flag is linked to.
    /// </summary>
    /// <param name="pullRequestId">The local identity of the linked row, or null when there is no link.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The retained observation, or null when there is no link.</returns>
    internal async Task<PullRequestRow?> FindLinkedAsync(string? pullRequestId, CancellationToken cancellationToken) =>
        pullRequestId is null
            ? null
            : await db.PullRequests.SingleAsync(pullRequest => pullRequest.PullRequestId == pullRequestId, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Stages an observation: a new row for an unknown pull request, or the retained row advanced by the observation.
    /// </summary>
    /// <param name="repositoryId">The stored identity of the catalog repository the observation is retained for.</param>
    /// <param name="observation">The validated provider observation.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The staged or updated row. Nothing is saved.</returns>
    /// <exception cref="InvalidDataException">The retained row is damaged.</exception>
    /// <remarks>Call it under the writer lock: the lookup and the staged row are atomic only there.</remarks>
    internal async Task<PullRequestRow> StageAsync(string repositoryId, PullRequest observation, CancellationToken cancellationToken)
    {
        PullRequestRepository target = observation.TargetRepository;
        string reference = observation.Reference;
        PullRequestRow? retained = await db.PullRequests
            .SingleOrDefaultAsync(
                row => row.RepositoryId == repositoryId
                    && row.ProviderPrKey == reference
                    && row.Provider == target.Provider
                    && row.ProviderOrganization == target.Organization
                    && row.NativeRepositoryId == target.NativeRepositoryId,
                cancellationToken)
            .ConfigureAwait(false);
        if (retained is null)
        {
            // The local identity is a storage key. Other Reviews rows reference it, and its value never
            // leaves this adapter.
            PullRequestRow added = PullRequestRowMapper.ToRow(observation, repositoryId, Guid.NewGuid().ToString("D"));
            db.PullRequests.Add(added);
            return added;
        }

        var pullRequest = PullRequestRowMapper.ToPullRequest(retained);
        pullRequest.ApplyObservation(observation);
        PullRequestRowMapper.Apply(pullRequest, retained);
        return retained;
    }

    /// <summary>
    /// Stages the choice to retain an observed pull request for review, unless it was already made.
    /// </summary>
    /// <param name="pullRequest">The staged or retained observation.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>Completion after the choice is staged. Nothing is saved.</returns>
    /// <remarks>Call it under the writer lock: the lookup and the staged row are atomic only there.</remarks>
    internal async Task RetainForReviewAsync(PullRequestRow pullRequest, CancellationToken cancellationToken)
    {
        bool retained = await db.WorkspacePullRequestReviews
            .AnyAsync(review => review.PullRequestId == pullRequest.PullRequestId, cancellationToken)
            .ConfigureAwait(false);
        if (!retained)
        {
            db.WorkspacePullRequestReviews.Add(new WorkspacePullRequestReviewRow { PullRequestId = pullRequest.PullRequestId });
        }
    }

    // The review memberships joined to their observations, inside the repositories in scope.
    private IQueryable<PullRequestRow> RetainedForReview(string[] repositories) =>
        from review in db.WorkspacePullRequestReviews
        join pullRequest in db.PullRequests on review.PullRequestId equals pullRequest.PullRequestId
        where repositories.Contains(pullRequest.RepositoryId)
        select pullRequest;
}
