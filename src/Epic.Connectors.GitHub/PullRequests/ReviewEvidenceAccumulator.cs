using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Collects the pages of one review evidence query into a single observation.
/// </summary>
/// <remarks>
/// Threads and checks page independently: a list that is complete is not requested again. The comment count,
/// the protection and the review decision come from the first page, because every later page is a later
/// observation. An accumulator serves one read and is not safe to share between threads.
/// </remarks>
internal sealed class ReviewEvidenceAccumulator
{
    private readonly GraphQlPager _threadPager = new();
    private readonly GraphQlPager _checkPager = new();
    private readonly List<CheckDto> _checks = [];
    private int _activeThreads;
    private int _resolvedThreads;
    private int? _commentCount;
    private ProtectionDto? _protection;
    private string? _decision;

    /// <summary>
    /// Gets the cursor for the next page of threads, or nothing for the first page.
    /// </summary>
    internal string? ThreadCursor { get; private set; }

    /// <summary>
    /// Gets the cursor for the next page of checks, or nothing for the first page.
    /// </summary>
    internal string? CheckCursor { get; private set; }

    internal bool ReadsThreads { get; private set; } = true;

    internal bool ReadsChecks { get; private set; } = true;

    internal bool IsComplete => !ReadsThreads && !ReadsChecks;

    /// <summary>
    /// Adds one answer of the query, which holds a page of each list that was still asked for.
    /// </summary>
    internal void Add(ReviewPullDto page)
    {
        if (_commentCount is null)
        {
            _commentCount = page.Comments.TotalCount;
            _protection = page.BaseRef?.BranchProtectionRule;
            _decision = page.ReviewDecision;
        }

        if (ReadsThreads)
        {
            AddThreads(page.ReviewThreads ?? throw GitHubFailure.InvalidResponse());
        }

        if (ReadsChecks)
        {
            AddChecks(page.Commits?.Nodes ?? throw GitHubFailure.InvalidResponse());
        }
    }

    internal PullRequestReviewObservation ToObservation() => new(
        ActiveThreads: _activeThreads,
        ResolvedThreads: _resolvedThreads,
        CommentCount: _commentCount ?? 0,
        Protection: _protection,
        Decision: _decision,
        Checks: _checks);

    /// <summary>
    /// Counts a thread only when it has comments, and adds its comments to the general ones.
    /// </summary>
    private void AddThreads(PageDto<ReviewThreadDto> threads)
    {
        foreach (ReviewThreadDto thread in threads.ReadNodes())
        {
            if (thread.Comments.TotalCount < 0)
            {
                throw GitHubFailure.InvalidResponse();
            }

            if (thread.Comments.TotalCount == 0)
            {
                continue;
            }

            if (thread.IsResolved)
            {
                _resolvedThreads++;
            }
            else
            {
                _activeThreads++;
            }

            _commentCount += thread.Comments.TotalCount;
        }

        ThreadCursor = _threadPager.Advance(threads.PageInfo);
        ReadsThreads = ThreadCursor is not null;
    }

    /// <summary>
    /// Reads the checks of the head commit. A commit without a rollup has no checks at all.
    /// </summary>
    private void AddChecks(CommitNodeDto[] commits)
    {
        RollupDto? rollup = commits.SingleOrDefault()?.Commit.StatusCheckRollup;

        if (rollup is null)
        {
            CheckCursor = null;
        }
        else
        {
            _checks.AddRange(rollup.Contexts.ReadNodes());
            CheckCursor = _checkPager.Advance(rollup.Contexts.PageInfo);
        }

        ReadsChecks = CheckCursor is not null;
    }
}
