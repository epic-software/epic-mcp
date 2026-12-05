using Epic.Connectors.Ado.Transport;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Reads one pull request with its commits, changed files, conversations and policies from one unchanged
/// revision.
/// </summary>
/// <remarks>
/// The pull request and its latest iteration are read before and after the evidence. When they disagree with
/// each other, or changed in between, the read fails as a stale revision, so evidence of two revisions is never
/// mixed.
/// </remarks>
internal sealed class AdoPullRequestEvidenceReader
{
    private readonly AdoPullRequestScope _scope;

    /// <summary>
    /// Creates the reader for one admitted pull request.
    /// </summary>
    internal AdoPullRequestEvidenceReader(AdoPullRequestScope scope) => _scope = scope;

    /// <summary>
    /// Reads the evidence.
    /// </summary>
    /// <returns>The pull request and its evidence, all of one revision.</returns>
    /// <exception cref="PullRequestAccessException">
    /// The pull request moved while it was read (<see cref="PullRequestFailureKind.StaleRevision"/>), Azure
    /// DevOps answered with another pull request (<see cref="PullRequestFailureKind.IdentityMismatch"/>) or an
    /// answer is malformed (<see cref="PullRequestFailureKind.InvalidResponse"/>).
    /// </exception>
    internal async Task<AdoPullRequestEvidence> ReadAsync()
    {
        AdoPullRequest pullRequest = await _scope.ReadPullRequestAsync().ConfigureAwait(false);
        Guid projectId = pullRequest.ProjectId ?? throw AdoFailure.InvalidResponse();
        GitPullRequestIteration? iteration = await _scope.ReadLatestIterationAsync().ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(pullRequest.SourceCommit)
            || string.IsNullOrWhiteSpace(pullRequest.TargetCommit)
            || iteration is null
            || iteration.Id is not > 0
            || iteration.SourceRefCommit?.CommitId != pullRequest.SourceCommit)
        {
            throw StaleRevision("The pull request iteration differs from its summary. Retry the read.");
        }

        Task<IReadOnlyList<PullRequestCommitDto>> commits = ReadCommitsAsync();
        Task<IReadOnlyList<AdoFileChange>> changes = new AdoFileChangeReader(_scope).ReadAsync(iteration);
        Task<AdoThreadCounts> threads = ReadThreadCountsAsync();
        Task<AdoPolicyEvidence> policies = new AdoPullRequestPolicyReader(_scope.Connection)
            .ReadAsync(projectId, _scope.Number, _scope.CancellationToken);
        await Task.WhenAll(commits, changes, threads, policies).ConfigureAwait(false);

        AdoPullRequest observed = await _scope.ReadPullRequestAsync().ConfigureAwait(false);
        GitPullRequestIteration? latest = await _scope.ReadLatestIterationAsync().ConfigureAwait(false);

        // The iteration number exposes a force push even when its final commit equals the one of the first read.
        if (iteration.Id != latest?.Id || !IsSameRevision(pullRequest, observed))
        {
            throw StaleRevision("The pull request changed while its details were loading. Retry the read.");
        }

        return new AdoPullRequestEvidence(
            pullRequest,
            await commits.ConfigureAwait(false),
            await changes.ConfigureAwait(false),
            await threads.ConfigureAwait(false),
            await policies.ConfigureAwait(false));
    }

    private async Task<IReadOnlyList<PullRequestCommitDto>> ReadCommitsAsync()
    {
        if (_scope.Connection is not IAdoPullRequestCommitPages pages)
        {
            throw new PullRequestAccessException("This Azure DevOps connection cannot read pull request commits.", PullRequestFailureKind.UnsupportedOperation);
        }

        var commits = new List<PullRequestCommitDto>();
        var seenTokens = new HashSet<string>(StringComparer.Ordinal);
        string? continuation = null;
        do
        {
            AdoPullRequestCommitPage page = await pages.ReadCommitPageAsync(
                _scope.Project, _scope.Repository, _scope.Number, continuation, _scope.CancellationToken).ConfigureAwait(false);
            if (page.Commits is null || page.Commits.Any(commit => commit?.Id is null || commit.Author is null))
            {
                throw AdoFailure.InvalidResponse();
            }

            commits.AddRange(page.Commits);
            continuation = page.ContinuationToken;
            if (continuation is not null && (page.Commits.Count == 0 || !seenTokens.Add(continuation)))
            {
                throw AdoFailure.InvalidResponse();
            }
        }
        while (continuation is not null);

        return commits;
    }

    private async Task<AdoThreadCounts> ReadThreadCountsAsync()
    {
        List<GitPullRequestCommentThread> threads = await _scope.Git.GetThreadsAsync(
            _scope.Project, _scope.Repository, _scope.Number, cancellationToken: _scope.CancellationToken).ConfigureAwait(false);
        if (threads is null || threads.Any(thread => thread is null || (thread.Comments?.Any(comment => comment is null) ?? false)))
        {
            throw AdoFailure.InvalidResponse();
        }

        return AdoThreadCounts.From(threads);
    }

    /// <summary>
    /// Compares what identifies the revision of a pull request: its commits, its refs and its repositories.
    /// </summary>
    private static bool IsSameRevision(AdoPullRequest first, AdoPullRequest second) =>
        first.SourceCommit == second.SourceCommit
        && first.TargetCommit == second.TargetCommit
        && first.SourceRefName == second.SourceRefName
        && first.TargetRefName == second.TargetRefName
        && first.RepositoryId == second.RepositoryId
        && first.SourceRepositoryId == second.SourceRepositoryId;

    private static PullRequestAccessException StaleRevision(string message) =>
        new(message, PullRequestFailureKind.StaleRevision);
}
