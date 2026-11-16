using System.Globalization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Projects what the connector read onto the Reviews contract. Nothing here reaches Azure DevOps.
/// </summary>
internal static class AdoPullRequestMapping
{
    /// <summary>
    /// Creates the preview of one pull request, with its description and reviewers.
    /// </summary>
    /// <param name="address">The repository the origin of the checkout names.</param>
    /// <param name="pullRequest">The pull request as Azure DevOps answered it.</param>
    /// <param name="observedAtUtc">When the pull request was read.</param>
    internal static PullRequestPreviewDto CreatePreview(
        AdoRepositoryAddress address, AdoPullRequest pullRequest, DateTimeOffset observedAtUtc) =>
        new(CreateSnapshot(address, pullRequest, observedAtUtc), pullRequest.Description, pullRequest.MergeStatus,
            pullRequest.Reviewers.ToArray());

    /// <summary>
    /// Creates the observation of one pull request. Every spelling of the same origin yields the same identity,
    /// while the web address keeps the host form of the origin.
    /// </summary>
    /// <param name="address">The repository the origin of the checkout names.</param>
    /// <param name="pullRequest">The pull request as Azure DevOps answered it.</param>
    /// <param name="observedAtUtc">When the pull request was read.</param>
    internal static PullRequestSnapshotDto CreateSnapshot(
        AdoRepositoryAddress address, AdoPullRequest pullRequest, DateTimeOffset observedAtUtc)
    {
        string organization = address.Organization.Key;
        return new PullRequestSnapshotDto(
            TargetRepository: new(AdoRepositoryAddress.ProviderName, organization, pullRequest.RepositoryId.ToString("D")),
            Number: pullRequest.Number,
            ExternalReference: null,
            SourceRepository: new(AdoRepositoryAddress.ProviderName, organization, pullRequest.SourceRepositoryId.ToString("D")),
            SourceRefName: pullRequest.SourceRefName,
            TargetRefName: pullRequest.TargetRefName,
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
    /// Creates the evidence of one pull request.
    /// </summary>
    /// <param name="address">The repository the origin of the checkout names.</param>
    /// <param name="evidence">The pull request with what was read about it.</param>
    internal static PullRequestEvidenceDto CreateEvidence(AdoRepositoryAddress address, AdoPullRequestEvidence evidence)
    {
        AdoPullRequest pullRequest = evidence.PullRequest;
        Uri pullRequestWebUrl = CreatePullRequestWebUrl(address, pullRequest.Number);
        return new PullRequestEvidenceDto(
            CreatedBy: pullRequest.CreatedBy,
            SourceBranch: GitRefs.BranchName(pullRequest.SourceRefName),
            TargetBranch: GitRefs.BranchName(pullRequest.TargetRefName),
            Description: pullRequest.Description,
            MergeStatus: pullRequest.MergeStatus,
            Commits: evidence.Commits.ToArray(),
            Changes: evidence.Changes.Select(change => CreateChange(change, pullRequestWebUrl)).ToArray(),
            Reviewers: pullRequest.Reviewers.ToArray(),
            Policies: evidence.Policies.Policies.ToArray(),
            ActiveThreads: evidence.Threads.Active,
            ResolvedThreads: evidence.Threads.Resolved,
            CommentCount: evidence.Threads.CommentCount,
            RequiredApprovals: evidence.Policies.RequiredApprovals);
    }

    private static PullRequestChangeDto CreateChange(AdoFileChange change, Uri pullRequestWebUrl) =>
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
