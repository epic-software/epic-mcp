using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews;

/// <summary>
/// Keeps pull request transport fields independent of the aggregate that validates their identity.
/// </summary>
public static class PullRequestPayloadMapper
{
    /// <summary>
    /// Validates an incoming observation through the domain invariants.
    /// </summary>
    /// <param name="payload">The caller's pull request observation.</param>
    /// <returns>A validated observation with a canonical reference.</returns>
    /// <exception cref="ReviewRuleException">The identity, reference or observation fields are invalid.</exception>
    public static PullRequest ToDomain(PullRequestPayload payload) => new(
        payload.TargetRepository is { } target ? ToDomain(target) : throw new ReviewRuleException("A pull request requires a target repository.", nameof(payload.TargetRepository)),
        payload.Number, payload.ExternalReference, payload.SourceRepository is { } source ? ToDomain(source) : null,
        payload.SourceRefName, payload.TargetRefName, payload.Title, payload.Status, payload.IsDraft, payload.CreatedBy,
        payload.CreatedAtUtc, payload.ClosedAtUtc, payload.WebUrl, payload.ObservedAtUtc);

    /// <summary>
    /// Projects the observation without exposing aggregate members to consumers.
    /// </summary>
    /// <param name="value">The validated observation.</param>
    /// <returns>The public fields, including the canonical reference assigned by the domain.</returns>
    public static PullRequestPayload FromDomain(PullRequest value) => new(
        FromDomain(value.TargetRepository), value.Number, value.ExternalReference,
        value.SourceRepository is { } source ? FromDomain(source) : null,
        value.SourceRefName, value.TargetRefName, value.Title, value.Status, value.IsDraft, value.CreatedBy,
        value.CreatedAtUtc, value.ClosedAtUtc, value.WebUrl, value.ObservedAtUtc)
    { Reference = value.Reference };

    private static PullRequestRepository ToDomain(PullRequestRepositoryPayload payload) =>
        new(payload.Provider, payload.Organization, payload.NativeRepositoryId);

    private static PullRequestRepositoryPayload FromDomain(PullRequestRepository value) =>
        new(value.Provider, value.Organization, value.NativeRepositoryId);
}
