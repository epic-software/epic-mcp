using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Moves pull request facts between the provider contracts and the Reviews model.
/// </summary>
internal static class PullRequestMapping
{
    /// <summary>
    /// Applies the Reviews rules to provider fields that were never checked.
    /// </summary>
    /// <param name="value">The provider observation.</param>
    /// <returns>The validated observation.</returns>
    /// <exception cref="ReviewRuleException">The provider fields break a rule of the model.</exception>
    internal static PullRequest ToDomain(PullRequestSnapshotDto value) => new(
        targetRepository: Repository(value.TargetRepository),
        number: value.Number,
        externalReference: value.ExternalReference,
        sourceRepository: value.SourceRepository is null ? null : Repository(value.SourceRepository),
        sourceRefName: value.SourceRefName,
        targetRefName: value.TargetRefName,
        title: value.Title,
        status: value.Status,
        isDraft: value.IsDraft,
        createdBy: value.CreatedBy,
        createdAtUtc: value.CreatedAtUtc,
        closedAtUtc: value.ClosedAtUtc,
        webUrl: value.WebUrl,
        observedAtUtc: value.ObservedAtUtc);

    /// <summary>
    /// Writes a retained identity in the form providers and tools exchange.
    /// </summary>
    /// <param name="identity">The retained pull request identity.</param>
    /// <returns>The provider repository and the canonical reference.</returns>
    internal static PullRequestLocatorDto ToLocator(PullRequestIdentity identity) => new(
        new ProviderRepositoryDto(identity.Repository.Provider, identity.Repository.Organization, identity.Repository.NativeRepositoryId),
        identity.Reference);

    /// <summary>
    /// Builds the summary both the catalog and the review answers show.
    /// </summary>
    /// <param name="pullRequest">The provider observation.</param>
    /// <param name="description">The description text of the pull request, or null.</param>
    /// <param name="isLocal">Whether the pull request is retained as a local review.</param>
    /// <returns>The summary.</returns>
    internal static PullRequestSummary ToSummary(PullRequestSnapshotDto pullRequest, string? description, bool isLocal) => new(
        Identity: pullRequest.Identity,
        Number: pullRequest.Number,
        ExternalReference: pullRequest.ExternalReference,
        Title: pullRequest.Title,
        CreatedBy: pullRequest.CreatedBy,
        Description: description,
        Status: pullRequest.Status,
        IsDraft: pullRequest.IsDraft,
        WebUrl: pullRequest.WebUrl?.AbsoluteUri,
        ObservedAtUtc: pullRequest.ObservedAtUtc,
        IsLocal: isLocal);

    private static PullRequestRepository Repository(ProviderRepositoryDto value) =>
        new(value.Provider, value.Organization, value.NativeRepositoryId);
}
