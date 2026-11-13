using System.Globalization;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Keeps provider projection independent of connection lifetime and operation recovery.
/// </summary>
internal static class AdoPullRequestMapping
{
    /// <summary>
    /// Preserves overview text without requiring another provider request.
    /// </summary>
    internal static PullRequestPreviewDto CreatePreview(
        AdoRepositoryAddress address, PullRequestInfo pullRequest, DateTimeOffset observedAtUtc) =>
        new(CreateSnapshot(address, pullRequest, observedAtUtc), pullRequest.Description, pullRequest.MergeStatus,
            pullRequest.Reviewers.Select(CreateReviewer).ToArray());

    /// <summary>
    /// Gives equivalent origin aliases one stable identity while preserving their provider web address.
    /// </summary>
    internal static PullRequestSnapshotDto CreateSnapshot(
        AdoRepositoryAddress address, PullRequestInfo pullRequest, DateTimeOffset observedAtUtc)
    {
        if (pullRequest.Number <= 0 || pullRequest.RepositoryId == Guid.Empty)
        {
            throw AdoPullRequestFailure.InvalidResponse();
        }

        string organization = AdoRepositoryAddress.OrganizationKey(address.OrganizationUrl);
        ProviderRepositoryDto? sourceRepository = pullRequest.SourceRepositoryId is { } sourceRepositoryId
            ? new("ado", organization, sourceRepositoryId.ToString("D"))
            : null;
        return new PullRequestSnapshotDto(
            TargetRepository: new("ado", organization, pullRequest.RepositoryId.ToString("D")),
            Number: pullRequest.Number,
            ExternalReference: null,
            SourceRepository: sourceRepository,
            SourceRefName: "refs/heads/" + pullRequest.SourceBranch,
            TargetRefName: "refs/heads/" + pullRequest.TargetBranch,
            Title: pullRequest.Title,
            Status: pullRequest.Status,
            IsDraft: pullRequest.IsDraft,
            CreatedBy: pullRequest.CreatedBy,
            CreatedAtUtc: pullRequest.CreatedAtUtc,
            ClosedAtUtc: pullRequest.ClosedAtUtc,
            WebUrl: CreatePullRequestWebUrl(address, pullRequest.Number),
            ObservedAtUtc: observedAtUtc);
    }

    /// <summary>
    /// Keeps native evidence meanings visible instead of hiding them in a positional constructor.
    /// </summary>
    internal static PullRequestEvidenceDto CreateEvidence(PullRequestDetail detail, Uri pullRequestWebUrl) =>
        new(
            CreatedBy: detail.Summary.CreatedBy,
            SourceBranch: detail.Summary.SourceBranch,
            TargetBranch: detail.Summary.TargetBranch,
            Description: detail.Summary.Description,
            MergeStatus: detail.Summary.MergeStatus,
            Commits: detail.Commits.Select(commit => new PullRequestCommitDto(commit.Id, commit.Author, commit.Comment)).ToArray(),
            Changes: detail.Changes.Select(change => CreateChange(change, pullRequestWebUrl)).ToArray(),
            Reviewers: detail.Summary.Reviewers.Select(CreateReviewer).ToArray(),
            Policies: detail.Policies.Select(policy => new PullRequestPolicyDto(policy.Name, policy.Status, policy.IsBlocking)).ToArray(),
            ActiveThreads: detail.Threads.Active,
            ResolvedThreads: detail.Threads.Resolved,
            CommentCount: detail.Threads.CommentCount,
            RequiredApprovals: detail.RequiredApprovals);

    private static PullRequestReviewerDto CreateReviewer(PullRequestReviewer reviewer) =>
        new(reviewer.DisplayName, reviewer.IsRequired, (int)reviewer.Vote);

    private static PullRequestChangeDto CreateChange(PullRequestChange change, Uri pullRequestWebUrl) =>
        new(
            Path: change.Path,
            ChangeType: change.ChangeType,
            AddedLines: change.AddedLines,
            ModifiedLines: change.ModifiedLines,
            RemovedLines: change.RemovedLines,
            WebUrl: pullRequestWebUrl.AbsoluteUri + "?_a=files&path=" + Uri.EscapeDataString(change.Path),
            OriginalPath: change.OriginalPath);

    private static Uri CreatePullRequestWebUrl(AdoRepositoryAddress address, int pullRequestNumber)
    {
        string organizationUrl = address.OrganizationUrl.AbsoluteUri.TrimEnd('/');
        string project = Uri.EscapeDataString(address.Project);
        string repository = Uri.EscapeDataString(address.Repository);
        string number = pullRequestNumber.ToString(CultureInfo.InvariantCulture);
        return new Uri($"{organizationUrl}/{project}/_git/{repository}/pullrequest/{number}");
    }
}
