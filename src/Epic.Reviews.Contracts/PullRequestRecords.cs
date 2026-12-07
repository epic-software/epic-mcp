using System.ComponentModel;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts;

/// <summary>
/// Projects review status without exposing retained domain objects.
/// </summary>
/// <param name="Identity">Provider repository and pull request reference.</param>
/// <param name="Number">Number of the pull request at its provider, or null when it has none.</param>
/// <param name="ExternalReference">Provider text that identifies a pull request without a number, or null.</param>
/// <param name="Title">Title as the provider reports it, or null.</param>
/// <param name="CreatedBy">Display name of the author, or null.</param>
/// <param name="Description">Description as the provider reports it, or null.</param>
/// <param name="Status">State of the pull request, such as Active, Completed or Abandoned, or null.</param>
/// <param name="IsDraft">Whether the pull request is a draft, or null when unknown.</param>
/// <param name="WebUrl">Address of the pull request page, or null.</param>
/// <param name="ObservedAtUtc">When Epic read these values from the provider, as an ISO 8601 time.</param>
/// <param name="IsLocal">True when the pull request is retained for review in Epic.</param>
/// <remarks>
/// Nullable provider fields represent information absent from the retained observation. ObservedAtUtc
/// records when that observation was captured; reading this DTO does not refresh provider state.
/// IsLocal records whether the pull request has been admitted as a local review. Provider ownership is unchanged.
/// </remarks>
public sealed record PullRequestSummary(
    PullRequestLocatorDto Identity,
    long? Number,
    string? ExternalReference,
    string? Title,
    string? CreatedBy,
    string? Description,
    string? Status,
    bool? IsDraft,
    string? WebUrl,
    DateTimeOffset ObservedAtUtc,
    bool IsLocal);

/// <summary>
/// Lets the app match reviews using complete provider identity.
/// </summary>
/// <param name="RepositoryId">ID of the registered repository.</param>
/// <param name="Identity">Provider repository and pull request reference.</param>
public sealed record PullRequestReviewReference(Guid RepositoryId, PullRequestLocatorDto Identity);
