using Epic.Providers.Contracts.PullRequests;
using Epic.Providers.Contracts.Repositories;
using Epic.Labs.Reviews.Domain.PullRequests;

namespace Epic.Labs.Reviews;

/// <summary>
/// Validates external facts before they enter the Reviews model.
/// </summary>
internal static class PullRequestMapping
{
    /// <summary>Applies Reviews invariants to untrusted provider fields.</summary>
    internal static PullRequest ToDomain(PullRequestSnapshotDto value) => new(
        Repository(value.TargetRepository), value.Number, value.ExternalReference,
        value.SourceRepository is null ? null : Repository(value.SourceRepository), value.SourceRefName, value.TargetRefName,
        value.Title, value.Status, value.IsDraft, value.CreatedBy, value.CreatedAtUtc, value.ClosedAtUtc, value.WebUrl, value.ObservedAtUtc);

    private static PullRequestRepository Repository(ProviderRepositoryDto value) =>
        new(value.Provider, value.Organization, value.NativeRepositoryId);
}
