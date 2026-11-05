using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Ado.Connector;

/// <summary>
/// Reads pull requests through the Azure DevOps Git and policy clients.
/// </summary>
public sealed class PullRequestService(GitHttpClient gitClient, PolicyHttpClient policyClient) : IPullRequestService
{
    private const int PageSize = 100;
    private const string MinimumApproverCountSetting = "minimumApproverCount";
    private static readonly Guid MinimumReviewersPolicy = new("fa4e907d-c16b-4a4c-9dfa-4906e5d171dd");

    /// <inheritdoc />
    public async Task<IReadOnlyList<PullRequestInfo>> ListAsync(string project, string repository, CancellationToken cancellationToken)
    {
        var criteria = new GitPullRequestSearchCriteria { Status = PullRequestStatus.All };
        var result = new List<PullRequestInfo>();
        List<GitPullRequest> page;
        do
        {
            page = await gitClient.GetPullRequestsAsync(project, repository, criteria, skip: result.Count, top: PageSize, cancellationToken: cancellationToken);
            result.AddRange(page.Select(ToInfo));
        }
        while (page.Count == PageSize);
        return result;
    }

    /// <inheritdoc />
    public async Task<PullRequestDetail> GetAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var pullRequest = await gitClient.GetPullRequestAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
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

    private async Task<IReadOnlyList<PullRequestChange>> ChangesAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var iterations = await gitClient.GetPullRequestIterationsAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        var latest = iterations.Max(iteration => iteration.Id!.Value);
        var result = new List<PullRequestChange>();
        int? top = null, skip = null;
        do
        {
            var page = await gitClient.GetPullRequestIterationChangesAsync(project, repository, pullRequestNumber, latest, top, skip, compareTo: 0, cancellationToken: cancellationToken);
            result.AddRange(page.ChangeEntries.Where(change => !change.Item.IsFolder).Select(change => new PullRequestChange(change.Item.Path, change.ChangeType.ToString())));
            top = page.NextTop;
            skip = page.NextSkip;
        }
        while (top > 0);
        return result;
    }

    private async Task<PullRequestThreads> ThreadsAsync(string project, string repository, int pullRequestNumber, CancellationToken cancellationToken)
    {
        var threads = await gitClient.GetThreadsAsync(project, repository, pullRequestNumber, cancellationToken: cancellationToken);
        var conversations = threads.Where(thread => !thread.IsDeleted && (thread.Comments ?? []).Any(comment => comment.CommentType != CommentType.System)).ToArray();
        return new(
            conversations.Count(thread => thread.Status is CommentThreadStatus.Active or CommentThreadStatus.Pending),
            conversations.Count(thread => thread.Status is CommentThreadStatus.Fixed or CommentThreadStatus.WontFix or CommentThreadStatus.Closed or CommentThreadStatus.ByDesign));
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
        (pullRequest.Reviewers ?? []).Select(reviewer => new PullRequestReviewer(reviewer.DisplayName, reviewer.IsRequired, (ReviewerVote)reviewer.Vote)).ToArray());
}
