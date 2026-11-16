using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// One pull request as Azure DevOps answered it, after the answer was checked for everything the connector
/// reads from it.
/// </summary>
/// <remarks>
/// An instance exists only after <see cref="From"/> accepted the answer, so no later code has to deal with a
/// missing repository, author or ref. Instances are immutable.
/// </remarks>
internal sealed record AdoPullRequest
{
    private AdoPullRequest()
    {
    }

    /// <summary>
    /// Gets the number of the pull request. Always positive.
    /// </summary>
    internal required int Number { get; init; }

    /// <summary>
    /// Gets the id of the repository the pull request targets. Never <see cref="Guid.Empty"/>.
    /// </summary>
    internal required Guid RepositoryId { get; init; }

    /// <summary>
    /// Gets the id of the repository the source branch lives in, which differs from
    /// <see cref="RepositoryId"/> for a fork.
    /// </summary>
    internal required Guid SourceRepositoryId { get; init; }

    /// <summary>
    /// Gets the id of the project, or <see langword="null"/> when the answer did not carry one.
    /// </summary>
    internal required Guid? ProjectId { get; init; }

    /// <summary>
    /// Gets the title, or <see langword="null"/> when the answer did not carry one.
    /// </summary>
    internal required string? Title { get; init; }

    /// <summary>
    /// Gets the description, or <see langword="null"/> when the author gave none.
    /// </summary>
    internal required string? Description { get; init; }

    /// <summary>
    /// Gets the lifecycle status in the SDK's own word, such as <c>Active</c>.
    /// </summary>
    internal required string Status { get; init; }

    /// <summary>
    /// Gets the result of the merge preview in the SDK's own word, such as <c>Succeeded</c>.
    /// </summary>
    internal required string MergeStatus { get; init; }

    /// <summary>
    /// Gets whether the pull request is a draft.
    /// </summary>
    internal required bool IsDraft { get; init; }

    /// <summary>
    /// Gets the display name of the author.
    /// </summary>
    internal required string CreatedBy { get; init; }

    /// <summary>
    /// Gets the full name of the source ref, such as <c>refs/heads/topic</c>.
    /// </summary>
    internal required string SourceRefName { get; init; }

    /// <summary>
    /// Gets the full name of the target ref, such as <c>refs/heads/main</c>.
    /// </summary>
    internal required string TargetRefName { get; init; }

    /// <summary>
    /// Gets the commit at the head of the source branch as the merge preview saw it, or
    /// <see langword="null"/> when there is no preview yet.
    /// </summary>
    internal required string? SourceCommit { get; init; }

    /// <summary>
    /// Gets the commit at the head of the target branch as the merge preview saw it, or
    /// <see langword="null"/> when there is no preview yet.
    /// </summary>
    internal required string? TargetCommit { get; init; }

    /// <summary>
    /// Gets the reviewers with their vote on the Azure DevOps scale, from -10 to 10.
    /// </summary>
    internal required IReadOnlyList<PullRequestReviewerDto> Reviewers { get; init; }

    /// <summary>
    /// Gets when Azure DevOps created the pull request, in UTC.
    /// </summary>
    internal required DateTimeOffset CreatedAtUtc { get; init; }

    /// <summary>
    /// Gets when the pull request was closed, in UTC, or <see langword="null"/> while it is open.
    /// </summary>
    internal required DateTimeOffset? ClosedAtUtc { get; init; }

    /// <summary>
    /// Checks one answer of the Git client and keeps what the connector reads from it.
    /// </summary>
    /// <param name="pullRequest">The answer. May be <see langword="null"/>.</param>
    /// <returns>The checked pull request.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The answer lacks its number, repository, author or refs, or holds an empty reviewer
    /// (<see cref="PullRequestFailureKind.InvalidResponse"/>).
    /// </exception>
    internal static AdoPullRequest From(GitPullRequest? pullRequest)
    {
        if (pullRequest?.Repository is null
            || pullRequest.PullRequestId <= 0
            || pullRequest.Repository.Id == Guid.Empty
            || pullRequest.CreatedBy?.DisplayName is null
            || string.IsNullOrEmpty(pullRequest.SourceRefName)
            || string.IsNullOrEmpty(pullRequest.TargetRefName)
            || (pullRequest.Reviewers?.Any(reviewer => reviewer is null) ?? false))
        {
            throw AdoFailure.InvalidResponse();
        }

        Guid? projectId = pullRequest.Repository.ProjectReference?.Id;
        return new AdoPullRequest
        {
            Number = pullRequest.PullRequestId,
            RepositoryId = pullRequest.Repository.Id,
            SourceRepositoryId = pullRequest.ForkSource?.Repository?.Id ?? pullRequest.Repository.Id,
            ProjectId = projectId == Guid.Empty ? null : projectId,
            Title = pullRequest.Title,
            Description = pullRequest.Description,
            Status = pullRequest.Status.ToString(),
            MergeStatus = pullRequest.MergeStatus.ToString(),
            IsDraft = pullRequest.IsDraft ?? false,
            CreatedBy = pullRequest.CreatedBy.DisplayName,
            SourceRefName = pullRequest.SourceRefName,
            TargetRefName = pullRequest.TargetRefName,
            SourceCommit = pullRequest.LastMergeSourceCommit?.CommitId,
            TargetCommit = pullRequest.LastMergeTargetCommit?.CommitId,
            Reviewers = (pullRequest.Reviewers ?? [])
                .Select(reviewer => new PullRequestReviewerDto(reviewer.DisplayName ?? "Unknown", reviewer.IsRequired, reviewer.Vote))
                .ToArray(),
            CreatedAtUtc = ToUtc(pullRequest.CreationDate),
            ClosedAtUtc = pullRequest.ClosedDate == default ? null : ToUtc(pullRequest.ClosedDate)
        };
    }

    /// <summary>
    /// Reads a date of the SDK, which carries UTC without saying so.
    /// </summary>
    private static DateTimeOffset ToUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
