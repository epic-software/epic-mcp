namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// Keeps Git evidence reads independent of policy authentication and SDK records.
/// </summary>
internal interface IPullRequestPolicyReader
{
    /// <summary>
    /// Reads policy state for the provider's stable project and pull request identities.
    /// </summary>
    Task<PullRequestPolicies> ReadAsync(Guid projectId, int pullRequestNumber, CancellationToken cancellationToken);
}

/// <summary>
/// Carries only the policy facts consumed by the pull request projection.
/// </summary>
internal sealed record PullRequestPolicies(IReadOnlyList<PullRequestPolicy> Items, int? RequiredApprovals);
