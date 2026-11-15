using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.PullRequests;
using static Epic.Connectors.GitHub.PullRequests.ConnectorLabels;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Combines complete provider reads before exposing evidence to Reviews.
/// </summary>
internal sealed class PullRequestEvidenceReader
{
    private const int MaximumChangedFiles = 3000;
    private const string Evidence = "files";

    private readonly GitHubRestClient _rest;
    private readonly PullRequestCommitReader _commitReader;
    private readonly PullRequestReviewReader _reviewReader;
    private readonly BranchRulesReader _rulesReader;

    /// <summary>
    /// Receives the readers that share its authenticated connection.
    /// </summary>
    internal PullRequestEvidenceReader(
        GitHubRestClient rest,
        PullRequestCommitReader commitReader,
        PullRequestReviewReader reviewReader,
        BranchRulesReader rulesReader)
    {
        ArgumentNullException.ThrowIfNull(rest);
        ArgumentNullException.ThrowIfNull(commitReader);
        ArgumentNullException.ThrowIfNull(reviewReader);
        ArgumentNullException.ThrowIfNull(rulesReader);

        _rest = rest;
        _commitReader = commitReader;
        _reviewReader = reviewReader;
        _rulesReader = rulesReader;
    }

    /// <summary>
    /// Rejects incomplete collections rather than presenting missing evidence as empty.
    /// </summary>
    internal async Task<PullRequestEvidenceDto> ReadAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        CancellationToken cancellationToken)
    {
        PullDto source = pullRequest.Source;

        // The list endpoint leaves these counts out; evidence needs the single pull request that carries them.
        if (source is not { Commits: { } expectedCommits, ChangedFiles: { } expectedFiles })
        {
            throw GitHubFailure.InvalidResponse();
        }

        if (expectedFiles > MaximumChangedFiles)
        {
            throw GitHubFailure.Incomplete(Evidence);
        }

        Task<IReadOnlyList<CommitDto>> commitsTask = _commitReader.ReadAsync(address, pullRequest, expectedCommits, cancellationToken);
        Task<IReadOnlyList<FileDto>> filesTask = _rest.ListAsync(
            GitHubRoutes.PullRequestFiles(address, pullRequest.Number),
            GitHubRestJsonContext.Default.FileDtoArray, pullRequest.RepositoryId, cancellationToken);
        Task<IReadOnlyList<ReviewDto>> reviewsTask = _rest.ListAsync(
            GitHubRoutes.PullRequestReviews(address, pullRequest.Number),
            GitHubRestJsonContext.Default.ReviewDtoArray, pullRequest.RepositoryId, cancellationToken);
        Task<IReadOnlyList<BranchRuleDto>?> rulesTask = _rulesReader.ReadAsync(address, pullRequest, cancellationToken);
        Task<PullRequestReviewObservation> observationTask = _reviewReader.ReadAsync(address, pullRequest, cancellationToken);

        await Task.WhenAll(commitsTask, filesTask, reviewsTask, rulesTask, observationTask).ConfigureAwait(false);

        IReadOnlyList<CommitDto> commits = await commitsTask.ConfigureAwait(false);
        IReadOnlyList<FileDto> files = await filesTask.ConfigureAwait(false);
        IReadOnlyList<ReviewDto> reviews = await reviewsTask.ConfigureAwait(false);
        IReadOnlyList<BranchRuleDto>? rules = await rulesTask.ConfigureAwait(false);
        PullRequestReviewObservation observation = await observationTask.ConfigureAwait(false);

        ValidateFiles(files, expectedFiles);

        var requirements = BranchRequirements.Combine(observation.Protection, rules ?? []);
        PullRequestPolicyDto[] policies = PullRequestPolicyMapping.Map(observation, requirements);
        if (rules is null)
        {
            policies =
            [
                .. policies,
                new PullRequestPolicyDto(
                    PolicyName.RepositoryRules,
                    PolicyStatuses.NotApplicable,
                    IsBlocking: false,
                    Note: PolicyNote.UnavailableOnPlan)
            ];
        }

        // A submitted review with a body is a comment that neither the general nor the thread counts include.
        int submittedReviewBodies = reviews.Count(review =>
            !string.IsNullOrWhiteSpace(review.Body) && review.State != ReviewState.Pending);

        return new PullRequestEvidenceDto(
            CreatedBy: source.User.Login,
            SourceBranch: source.Head.Ref,
            TargetBranch: source.Base.Ref,
            Description: source.Body,
            MergeStatus: PullRequestSnapshotMapping.MapMergeStatus(source),
            Commits: commits.Select(MapCommit).ToArray(),
            Changes: files.Select(FileChangeMapping.Map).ToArray(),
            Reviewers: ReviewerVotes.Fold(source, reviews),
            Policies: policies,
            ActiveThreads: observation.ActiveThreads,
            ResolvedThreads: observation.ResolvedThreads,
            CommentCount: observation.CommentCount + submittedReviewBodies,
            RequiredApprovals: requirements.RequiredApprovals);
    }

    private static PullRequestCommitDto MapCommit(CommitDto commit) => new(
        Id: commit.Sha,
        Author: commit.Commit.Author?.Name ?? UnknownAuthor,
        Comment: commit.Commit.Message);

    private static void ValidateFiles(IReadOnlyList<FileDto> files, int expectedCount)
    {
        if (files.Count != expectedCount
            || files.Select(file => file.Filename).Distinct(StringComparer.Ordinal).Count() != expectedCount)
        {
            throw GitHubFailure.Incomplete(Evidence);
        }
    }
}
