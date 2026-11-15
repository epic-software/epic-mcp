using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using static Epic.Connectors.GitHub.PullRequests.ConnectorLabels;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Describes a verified pull request for Reviews: its identity, its state and when it was observed.
/// </summary>
internal static class PullRequestSnapshotMapping
{
    /// <summary>
    /// Adds what a list or a quick view shows beside the snapshot: description, merge state and reviewer votes.
    /// </summary>
    internal static PullRequestPreviewDto MapPreview(
        VerifiedPullRequest pullRequest,
        IReadOnlyList<ReviewDto> reviews,
        DateTimeOffset observedAt) => new(
            Observation: MapSnapshot(pullRequest, observedAt),
            Description: pullRequest.Source.Body,
            MergeStatus: MapMergeStatus(pullRequest.Source),
            Reviewers: ReviewerVotes.Fold(pullRequest.Source, reviews));

    internal static PullRequestSnapshotDto MapSnapshot(VerifiedPullRequest pullRequest, DateTimeOffset observedAt)
    {
        PullDto source = pullRequest.Source;

        return new PullRequestSnapshotDto(
            TargetRepository: MapRepository(pullRequest.BaseRepository),
            Number: pullRequest.Number,
            ExternalReference: null,
            SourceRepository: source.Head.Repo is null ? null : MapRepository(source.Head.Repo),
            SourceRefName: BranchPrefix + source.Head.Ref,
            TargetRefName: BranchPrefix + pullRequest.BaseBranch,
            Title: source.Title,
            Status: MapStatus(source),
            IsDraft: source.Draft,
            CreatedBy: source.User.Login,
            CreatedAtUtc: source.CreatedAt,
            ClosedAtUtc: source.ClosedAt,
            WebUrl: source.HtmlUrl,
            ObservedAtUtc: observedAt);
    }

    /// <summary>
    /// Gives a repository the key under which Reviews stores it: provider, organization address and native id.
    /// </summary>
    internal static ProviderRepositoryDto MapRepository(RepositoryDto repository) => new(
        Provider: GitHubRepositoryAddress.ProviderName,
        Organization: GitHubRepositoryAddress.GetOrganizationUrl(repository.Owner.Login),
        NativeRepositoryId: repository.Id.ToString(CultureInfo.InvariantCulture));

    internal static string MapMergeStatus(PullDto pullRequest) => pullRequest.MergeableState switch
    {
        MergeableState.Clean or MergeableState.Unstable => MergeStatuses.Succeeded,
        MergeableState.Dirty => MergeStatuses.Conflicts,
        MergeableState.Blocked => MergeStatuses.RejectedByPolicy,
        MergeableState.Behind or MergeableState.HasHooks => MergeStatuses.Queued,
        _ => MergeStatuses.NotSet
    };

    /// <summary>
    /// A merged pull request is completed however GitHub labels its state; a closed one without a merge is abandoned.
    /// </summary>
    private static string MapStatus(PullDto pullRequest)
    {
        if (pullRequest.MergedAt is not null)
        {
            return PullRequestStatuses.Completed;
        }

        return pullRequest.State == PullRequestState.Open ? PullRequestStatuses.Active : PullRequestStatuses.Abandoned;
    }
}
