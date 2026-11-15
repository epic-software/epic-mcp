using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Validates external facts before they enter the Reviews model.
/// </summary>
internal static class PullRequestMapping
{
    /// <summary>
    /// Applies Reviews invariants to untrusted provider fields.
    /// </summary>
    internal static PullRequest ToDomain(PullRequestSnapshotDto value) => new(
        Repository(value.TargetRepository), value.Number, value.ExternalReference,
        value.SourceRepository is null ? null : Repository(value.SourceRepository), value.SourceRefName, value.TargetRefName,
        value.Title, value.Status, value.IsDraft, value.CreatedBy, value.CreatedAtUtc, value.ClosedAtUtc, value.WebUrl, value.ObservedAtUtc);

    private static PullRequestRepository Repository(ProviderRepositoryDto value) =>
        new(value.Provider, value.Organization, value.NativeRepositoryId);
}
