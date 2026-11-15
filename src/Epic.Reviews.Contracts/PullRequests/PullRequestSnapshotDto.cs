using System.Globalization;
using Epic.Reviews.Contracts.Repositories;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps external and numeric references scoped to their provider repository.
/// </summary>
public sealed record PullRequestLocatorDto(ProviderRepositoryDto Repository, string Reference);

/// <summary>
/// Transfers observed provider facts without granting authority over a local review.
/// </summary>
public sealed record PullRequestSnapshotDto(ProviderRepositoryDto TargetRepository, long? Number, string? ExternalReference,
    ProviderRepositoryDto? SourceRepository, string? SourceRefName, string? TargetRefName,
    string? Title, string? Status, bool? IsDraft, string? CreatedBy, DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? ClosedAtUtc, Uri? WebUrl, DateTimeOffset ObservedAtUtc)
{
    /// <summary>
    /// Distinguishes provider numbering from opaque external references.
    /// </summary>
    public string Reference => Number is { } number ? "number:" + number.ToString(CultureInfo.InvariantCulture) : "external:" + ExternalReference;

    /// <summary>
    /// Keeps identity intact across provider and module boundaries.
    /// </summary>
    public PullRequestLocatorDto Identity => new(TargetRepository, Reference);
}

/// <summary>
/// Keeps provider description text available without a second request.
/// </summary>
public sealed record PullRequestPreviewDto(PullRequestSnapshotDto Observation, string? Description,
    string? MergeStatus = null, PullRequestReviewerDto[]? Reviewers = null);
