using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.GraphQl;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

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
        var evidence = new ReviewEvidenceAccumulator();

        do
        {
            var variables = new ReviewVariables(
                address.Owner, address.Repository, expected.Number,
                evidence.ThreadCursor, evidence.CheckCursor, evidence.ReadsThreads, evidence.ReadsChecks);
            ReviewDataDto data = await _graphQl.QueryAsync(
                new(address.CredentialOrigin, ProviderAccessKind.Reviews),
                PullRequestQueries.ReviewEvidence, variables,
                GitHubGraphQlJsonContext.Default.ReviewEvidenceRequest, GitHubGraphQlJsonContext.Default.ReviewEvidenceResponse,
                cancellationToken).ConfigureAwait(false);
            ReviewPullDto page = data.Repository?.PullRequest
                ?? throw new PullRequestAccessException("The GitHub pull request is no longer available.");

            // Every page is read at a later moment, so each one must still describe the revision that was asked for.
            if (page.HeadRefOid != expected.HeadRevision || page.BaseRefOid != expected.BaseRevision)
            {
                throw GitHubFailure.StaleRevision();
            }

            evidence.Add(page);
        }
        while (!evidence.IsComplete);

        return evidence.ToObservation();
    }
}
