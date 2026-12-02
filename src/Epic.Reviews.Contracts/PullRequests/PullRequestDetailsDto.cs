namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Pairs the observation of a pull request with the evidence that was read for the same revision.
/// </summary>
/// <param name="Observation">What the provider reported about the pull request itself.</param>
/// <param name="Evidence">The commits, changes, reviewers, policies and discussion of that pull request.</param>
public sealed record PullRequestDetailsDto(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence);
