using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;

namespace Epic.Ado.Connector.PullRequests;

/// <summary>
/// Reads pull requests through the Azure DevOps Git and policy clients.
/// </summary>
public sealed class PullRequestService(GitHttpClient gitClient, Func<CancellationToken, Task<PolicyHttpClient>> getPolicyClient) : IPullRequestService
{
    private const int PageSize = 100;
    private const int FileDiffBatchSize = 10;
    private const string MinimumApproverCountSetting = "minimumApproverCount";
    private static readonly Guid MinimumReviewersPolicy = new("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");

    /// <inheritdoc />
    public async Task<IReadOnlyList<PullRequestInfo>> ListAsync(string project, string repository, CancellationToken cancellationToken)
    {
        var criteria = new GitPullRequestSearchCriteria { Status = PullRequestStatus.Active };
        var result = new List<PullRequestInfo>();
        List<GitPullRequest> page;
        do
        {
            page = await gitClient.GetPullRequestsAsync(project, repository, criteria, skip: result.Count, top: PageSize, cancellationToken: cancellationToken);
            result.AddRange(page.Select(ToInfo));
        }
        while (page.Count == PageSize);
        return result.OrderByDescending(pull => pull.Number).ToArray();
    }

    /// <inheritdoc />
    public async Task<PullRequestInfo> ReadAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken) =>
        ToInfo(await gitClient.GetPullRequestAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken));

    /// <inheritdoc />
    public async Task<PullRequestDetail> GetAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var pullRequest = await gitClient.GetPullRequestAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        var policyClient = await getPolicyClient(cancellationToken);
        var commits = CommitsAsync(project, repository, pullRequestNumber, cancellationToken);
        var changes = ChangesAsync(project, repository, pullRequestNumber, cancellationToken);
        var threads = ThreadsAsync(project, repository, pullRequestNumber, cancellationToken);
        var evaluations = policyClient.GetPolicyEvaluationsAsync(project, ArtifactId(pullRequest.Repository.ProjectReference.Id, pullRequestNumber), cancellationToken: cancellationToken);
        await Task.WhenAll(commits, changes, threads, evaluations);
        var policies = await evaluations;
        return new(ToInfo(pullRequest), await commits, await changes, await threads, policies.Select(ToPolicy).ToArray(), RequiredApprovals(policies));
    }

    private async Task<IReadOnlyList<PullRequestCommit>> CommitsAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var commits = await gitClient.GetPullRequestCommitsAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        return commits.Select(commit => new PullRequestCommit(commit.CommitId, commit.Author.Name, commit.Comment)).ToArray();
    }

    /// <summary>Reads all files from the latest iteration and requests text diffs in provider-sized batches.</summary>
    internal async Task<IReadOnlyList<PullRequestChange>> ChangesAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var iterations = await gitClient.GetPullRequestIterationsAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        var latestIteration = iterations.OrderByDescending(iteration => iteration.Id).FirstOrDefault();
        if (latestIteration?.Id is not { } latest) return [];
        var result = new List<PullRequestChange>();
        int? top = null, skip = null;
        do
        {
            var page = await gitClient.GetPullRequestIterationChangesAsync(project, repository, pullRequestNumber, latest, top, skip, compareTo: 0, cancellationToken: cancellationToken);
            foreach (var change in page.ChangeEntries.Where(change => change.Item is { IsFolder: false }))
            {
                // Azure DevOps can omit the current path for a deleted file.
                var path = string.IsNullOrEmpty(change.Item.Path) ? change.OriginalPath : change.Item.Path;
                if (!string.IsNullOrEmpty(path))
                    result.Add(new(path, change.ChangeType.ToString()) { OriginalPath = change.OriginalPath });
            }
            top = page.NextTop;
            skip = page.NextSkip;
        }
        while (top > 0);
        if (latestIteration.CommonRefCommit?.CommitId is not { } baseline || latestIteration.SourceRefCommit?.CommitId is not { } target)
            return result;
        var diffs = new Dictionary<string, FileDiff>(StringComparer.Ordinal);
        foreach (var batch in result.Chunk(FileDiffBatchSize))
            await CollectDiffsAsync(batch);
        return result.Select(change => diffs.TryGetValue(change.Path, out var diff) && diff.LineDiffBlocks is not null
            ? WithCounts(change, diff.LineDiffBlocks) : change).ToArray();

        async Task CollectDiffsAsync(PullRequestChange[] batch)
        {
            var criteria = new FileDiffsCriteria
            {
                BaseVersionCommit = baseline, TargetVersionCommit = target,
                FileDiffParams = batch.Select(change => new FileDiffParams { Path = change.Path, OriginalPath = change.OriginalPath ?? change.Path })
            };
            try
            {
                foreach (var diff in await gitClient.GetFileDiffsAsync(criteria, project, repository, cancellationToken: cancellationToken))
                    diffs[diff.Path ?? diff.OriginalPath] = diff;
            }
            catch (VssServiceException error) when (error.Message.StartsWith("VS403420:", StringComparison.Ordinal))
            {
                // Azure DevOps rejects the whole batch when one path is unavailable at the requested commits.
                if (batch.Length > 1)
                    foreach (var change in batch)
                        await CollectDiffsAsync([change]);
            }
        }
    }

    /// <summary>Counts replaced lines once and keeps unmatched insertions and deletions separate.</summary>
    internal static PullRequestChange WithCounts(PullRequestChange change, IEnumerable<LineDiffBlock> blocks)
    {
        var added = 0;
        var modified = 0;
        var removed = 0;
        foreach (var block in blocks)
        {
            if (block.ChangeType == LineDiffBlockChangeType.Add) added += block.ModifiedLinesCount;
            else if (block.ChangeType == LineDiffBlockChangeType.Delete) removed += block.OriginalLinesCount;
            else if (block.ChangeType == LineDiffBlockChangeType.Edit)
            {
                var replaced = Math.Min(block.OriginalLinesCount, block.ModifiedLinesCount);
                modified += replaced;
                added += block.ModifiedLinesCount - replaced;
                removed += block.OriginalLinesCount - replaced;
            }
        }
        return change with { AddedLines = added, ModifiedLines = modified, RemovedLines = removed };
    }

    /// <summary>Reads comment and conversation counts from a single provider response.</summary>
    internal async Task<PullRequestThreads> ThreadsAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var threads = await gitClient.GetThreadsAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        var conversations = threads.Where(thread => !thread.IsDeleted && (thread.Comments ?? []).Any(comment => comment.CommentType != CommentType.System)).ToArray();
        return new(
            conversations.Count(thread => thread.Status is CommentThreadStatus.Active or CommentThreadStatus.Pending),
            conversations.Count(thread => thread.Status is CommentThreadStatus.Fixed or CommentThreadStatus.WontFix or CommentThreadStatus.Closed or CommentThreadStatus.ByDesign),
            conversations.Sum(thread => thread.Comments.Count(comment => !comment.IsDeleted && comment.CommentType != CommentType.System)));
    }

    private static string ArtifactId(Guid projectId, int pullRequestNumber) => $"vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestNumber}";

    private static int? RequiredApprovals(IEnumerable<PolicyEvaluationRecord> evaluations) => evaluations
        .Where(evaluation => evaluation.Configuration.Type.Id == MinimumReviewersPolicy && evaluation.Configuration.IsBlocking)
        .Max(evaluation => (int?)evaluation.Configuration.Settings[MinimumApproverCountSetting]);

    private static PullRequestPolicy ToPolicy(PolicyEvaluationRecord evaluation) =>
        new(evaluation.Configuration.Type.DisplayName, evaluation.Status.ToString() ?? "Unknown", evaluation.Configuration.IsBlocking);

    private static PullRequestInfo ToInfo(GitPullRequest pullRequest) => new(
        pullRequest.PullRequestId,
        pullRequest.Title,
        pullRequest.Status.ToString(),
        pullRequest.MergeStatus.ToString(),
        pullRequest.CreatedBy.DisplayName,
        GitRefs.BranchName(pullRequest.SourceRefName),
        GitRefs.BranchName(pullRequest.TargetRefName),
        pullRequest.Description,
        (pullRequest.Reviewers ?? []).Select(reviewer => new PullRequestReviewer(reviewer.DisplayName, reviewer.IsRequired, (ReviewerVote)reviewer.Vote)).ToArray())
        {
            RepositoryId = pullRequest.Repository.Id,
            SourceRepositoryId = pullRequest.ForkSource?.Repository?.Id ?? pullRequest.Repository.Id,
            IsDraft = pullRequest.IsDraft ?? false,
            CreatedAtUtc = new DateTimeOffset(DateTime.SpecifyKind(pullRequest.CreationDate, DateTimeKind.Utc)),
            ClosedAtUtc = pullRequest.ClosedDate == default ? null : new DateTimeOffset(DateTime.SpecifyKind(pullRequest.ClosedDate, DateTimeKind.Utc))
        };
}
