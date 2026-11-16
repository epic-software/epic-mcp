using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Projects review status without exposing retained domain objects.
/// </summary>
/// <remarks>
/// Nullable provider fields represent information absent from the retained observation. ObservedAtUtc
/// records when that observation was captured; reading this DTO does not refresh provider state.
/// IsLocal records whether the pull request has been admitted as a local review. Provider ownership is unchanged.
/// </remarks>
public sealed record PullRequestSummary(PullRequestLocatorDto Identity, long? Number, string? ExternalReference, string? Title,
    string? CreatedBy, string? Description, string? Status, bool? IsDraft, string? WebUrl, DateTimeOffset ObservedAtUtc, bool IsLocal);

/// <summary>
/// Lets the app match reviews using complete provider identity.
/// </summary>
public sealed record PullRequestReviewReference(Guid RepositoryId, PullRequestLocatorDto Identity);
