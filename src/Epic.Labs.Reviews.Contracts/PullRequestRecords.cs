using Epic.Providers.Contracts.PullRequests;

namespace Epic.Labs.Reviews.Contracts;

/// <summary>
/// Projects review status without exposing retained domain objects.
/// </summary>
public sealed record PullRequestSummary(PullRequestLocatorDto Identity, long? Number, string? ExternalReference, string? Title,
    string? CreatedBy, string? Description, string? Status, bool? IsDraft, string? WebUrl, DateTimeOffset ObservedAtUtc, bool IsLocal);

/// <summary>
/// Lets the app match reviews using complete provider identity.
/// </summary>
public sealed record PullRequestReviewReference(string RepositoryId, PullRequestLocatorDto Identity);
