using System.Globalization;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Combines complete provider reads before exposing evidence to Reviews.
/// </summary>
internal sealed class PullRequestEvidenceReader
{
    private const int MaximumChangedFiles = 3000;

    private readonly GitHubApiConnection _connection;
    private readonly PullRequestCommitReader _commitReader;
    private readonly PullRequestReviewReader _reviewReader;

    /// <summary>
    /// Keeps independent evidence operations on the same authenticated connection.
    /// </summary>
    internal PullRequestEvidenceReader(GitHubApiConnection connection)
    {
        _connection = connection;
        _commitReader = new PullRequestCommitReader(connection);
        _reviewReader = new PullRequestReviewReader(connection);
    }

    /// <summary>
    /// Rejects incomplete collections rather than presenting missing evidence as empty.
    /// </summary>
    internal async Task<PullRequestEvidenceDto> ReadAsync(
        GitHubRepositoryAddress address,
        PullDto pullRequest,
        CancellationToken cancellationToken)
    {
        if (pullRequest.Commits is null || pullRequest.ChangedFiles is null)
        {
            throw GitHubApiConnection.InvalidResponse();
        }

        if (pullRequest.ChangedFiles > MaximumChangedFiles)
        {
            throw CreateIncompleteException();
        }

        string path = $"{address.ApiPath}/pulls/{pullRequest.Number.ToString(CultureInfo.InvariantCulture)}";
        Task<IReadOnlyList<CommitDto>> commitsTask = _commitReader.ReadAsync(address, pullRequest, cancellationToken);
        Task<IReadOnlyList<FileDto>> filesTask = _connection.ListAsync<FileDto>($"{path}/files", cancellationToken, pullRequest.Base.Repo!.Id);
        Task<IReadOnlyList<ReviewDto>> reviewsTask = _connection.ListAsync<ReviewDto>($"{path}/reviews", cancellationToken, pullRequest.Base.Repo!.Id);
        Task<IReadOnlyList<BranchRuleDto>?> rulesTask = ReadRulesAsync(
            $"{address.ApiPath}/rules/branches/{Uri.EscapeDataString(pullRequest.Base.Ref)}",
            pullRequest.Base.Repo!.Id, cancellationToken);
        Task<PullRequestReviewObservation> observationTask = _reviewReader.ReadAsync(address, pullRequest, cancellationToken);

        await Task.WhenAll(commitsTask, filesTask, reviewsTask, rulesTask, observationTask).ConfigureAwait(false);

        IReadOnlyList<CommitDto> commits = await commitsTask.ConfigureAwait(false);
        IReadOnlyList<FileDto> files = await filesTask.ConfigureAwait(false);
        IReadOnlyList<ReviewDto> reviews = await reviewsTask.ConfigureAwait(false);
        IReadOnlyList<BranchRuleDto>? rules = await rulesTask.ConfigureAwait(false);
        PullRequestReviewObservation observation = await observationTask.ConfigureAwait(false);

        ValidateFiles(files, pullRequest.ChangedFiles.Value);

        (PullRequestPolicyDto[] policies, int? requiredApprovals) = PullRequestPolicyMapping.Map(observation, rules ?? []);
        if (rules is null)
        {
            policies = [.. policies, new("Repository rules", "Unavailable on this GitHub plan", false)];
        }
        int submittedReviewBodies = reviews.Count(review =>
            !string.IsNullOrWhiteSpace(review.Body) && review.State != "PENDING");

        return new PullRequestEvidenceDto(
            pullRequest.User.Login,
            pullRequest.Head.Ref,
            pullRequest.Base.Ref,
            pullRequest.Body,
            PullRequestMapping.MergeStatus(pullRequest),
            commits.Select(commit => new PullRequestCommitDto(
                commit.Sha, commit.Commit.Author?.Name ?? "Unknown", commit.Commit.Message)).ToArray(),
            files.Select(PullRequestMapping.File).ToArray(),
            PullRequestMapping.Reviewers(pullRequest, reviews),
            policies,
            observation.ActiveThreads,
            observation.ResolvedThreads,
            observation.CommentCount + submittedReviewBodies,
            requiredApprovals);
    }

    private async Task<IReadOnlyList<BranchRuleDto>?> ReadRulesAsync(string path, long repositoryId, CancellationToken token)
    {
        try
        {
            return await _connection.ListAsync<BranchRuleDto>(path, token, repositoryId).ConfigureAwait(false);
        }
        catch (GitHubRulesUnavailableException)
        {
            return null;
        }
    }

    private static void ValidateFiles(IReadOnlyList<FileDto> files, int expectedCount)
    {
        if (files.Count != expectedCount
            || files.Select(file => file.Filename).Distinct(StringComparer.Ordinal).Count() != expectedCount)
        {
            throw CreateIncompleteException();
        }
    }

    private static PullRequestAccessException CreateIncompleteException() => new(
        "GitHub returned incomplete files. The PR may exceed API limits or have changed.",
        PullRequestFailureKind.IncompleteDetail);
}
