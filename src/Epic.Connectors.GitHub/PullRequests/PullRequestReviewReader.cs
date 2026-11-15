using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Pages native conversations and checks independently without mixing pull request revisions.
/// </summary>
internal sealed class PullRequestReviewReader
{
    private readonly GitHubGraphQlClient _graphQl;

    /// <summary>
    /// Shares the GraphQL client of the connector.
    /// </summary>
    internal PullRequestReviewReader(GitHubGraphQlClient graphQl)
    {
        ArgumentNullException.ThrowIfNull(graphQl);

        _graphQl = graphQl;
    }

    /// <summary>
    /// Retains native thread resolution and provider review decisions for policy mapping.
    /// </summary>
    internal async Task<PullRequestReviewObservation> ReadAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest expected,
        CancellationToken cancellationToken)
    {
        var threadPager = new GraphQlPager();
        var checkPager = new GraphQlPager();
        string? threadCursor = null;
        string? checkCursor = null;
        var readThreads = true;
        var readChecks = true;
        var activeThreads = 0;
        var resolvedThreads = 0;
        int? commentCount = null;
        ProtectionDto? protection = null;
        string? decision = null;
        var checks = new List<CheckDto>();

        do
        {
            var variables = new ReviewVariables(
                address.Owner, address.Repository, expected.Number,
                threadCursor, checkCursor, readThreads, readChecks);
            ReviewDataDto data = await _graphQl.QueryAsync(
                PullRequestQueries.ReviewEvidence, variables,
                GitHubGraphQlJsonContext.Default.ReviewEvidenceRequest, GitHubGraphQlJsonContext.Default.ReviewEvidenceResponse,
                cancellationToken).ConfigureAwait(false);
            ReviewPullDto pullRequest = data.Repository?.PullRequest
                ?? throw new PullRequestAccessException("The GitHub pull request is no longer available.");

            ValidateRevision(pullRequest, expected);

            if (commentCount is null)
            {
                // Every page is a later observation. The review facts all come from the first one.
                commentCount = pullRequest.Comments.TotalCount;
                protection = pullRequest.BaseRef?.BranchProtectionRule;
                decision = pullRequest.ReviewDecision;
            }

            if (readThreads)
            {
                PageDto<ReviewThreadDto> page = pullRequest.ReviewThreads
                    ?? throw GitHubFailure.InvalidResponse();

                foreach (ReviewThreadDto thread in page.Nodes)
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
                        resolvedThreads++;
                    }
                    else
                    {
                        activeThreads++;
                    }

                    commentCount += thread.Comments.TotalCount;
                }

                threadCursor = threadPager.Next(page.PageInfo);
                readThreads = threadCursor is not null;
            }

            if (readChecks)
            {
                CommitNodeDto[] nodes = pullRequest.Commits?.Nodes
                    ?? throw GitHubFailure.InvalidResponse();
                RollupDto? rollup = nodes.SingleOrDefault()?.Commit.StatusCheckRollup;

                if (rollup is not null)
                {
                    checks.AddRange(rollup.Contexts.Nodes);
                    checkCursor = checkPager.Next(rollup.Contexts.PageInfo);
                }
                else
                {
                    checkCursor = null;
                }

                readChecks = checkCursor is not null;
            }
        }
        while (readThreads || readChecks);

        return new PullRequestReviewObservation(
            activeThreads, resolvedThreads, commentCount ?? 0, protection, decision, checks);
    }

    private static void ValidateRevision(ReviewPullDto observed, VerifiedPullRequest expected)
    {
        if (observed.HeadRefOid != expected.HeadRevision || observed.BaseRefOid != expected.BaseRevision)
        {
            throw GitHubFailure.StaleRevision();
        }
    }
}
