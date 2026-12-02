using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// The policy facts of one pull request.
/// </summary>
/// <param name="Policies">Every policy evaluation, blocking or not.</param>
/// <param name="RequiredApprovals">
/// The highest number of approvals a blocking minimum reviewers policy demands, or <see langword="null"/>
/// when there is no such policy.
/// </param>
internal sealed record AdoPolicyEvidence(IReadOnlyList<PullRequestPolicyDto> Policies, int? RequiredApprovals);
