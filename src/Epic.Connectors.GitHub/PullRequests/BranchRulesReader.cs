using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.PullRequests;

/// <summary>
/// Reads the rules of the base branch, and tells a plan without repository rules apart from a refused token.
/// </summary>
internal sealed class BranchRulesReader
{
    // GitHub refuses the rules of a private repository on a plan without them with exactly this sentence.
    private const string UnavailableOnPlan = "Upgrade to GitHub Pro or make this repository public to enable this feature.";

    private readonly GitHubRestClient _rest;

    /// <summary>
    /// Shares the REST client of the connector.
    /// </summary>
    internal BranchRulesReader(GitHubRestClient rest)
    {
        ArgumentNullException.ThrowIfNull(rest);

        _rest = rest;
    }

    /// <summary>
    /// Returns the rules, or nothing when the plan of this repository does not offer rules. Every other refusal
    /// is a failure, a rate limit included.
    /// </summary>
    internal Task<IReadOnlyList<BranchRuleDto>?> ReadAsync(
        GitHubRepositoryAddress address,
        VerifiedPullRequest pullRequest,
        CancellationToken cancellationToken) =>
        _rest.ListUnlessAsync(
            GitHubRoutes.BranchRules(address, pullRequest.BaseBranch),
            GitHubRestJsonContext.Default.BranchRuleDtoArray,
            pullRequest.RepositoryId,
            static refusal => refusal.Kind == PullRequestFailureKind.Permission && refusal.Message == UnavailableOnPlan,
            cancellationToken);
}
