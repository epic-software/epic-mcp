using System.ComponentModel;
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
public sealed record PullRequestSummary(
    [property: Description("Provider repository and pull request reference. Pass it unchanged as identity.")] PullRequestLocatorDto Identity,
    [property: Description("Number of the pull request at its provider, or null when it has none.")] long? Number,
    [property: Description("Provider text that identifies a pull request without a number, or null.")] string? ExternalReference,
    [property: Description("Title as the provider reports it, or null.")] string? Title,
    [property: Description("Display name of the author, or null.")] string? CreatedBy,
    [property: Description("Description as the provider reports it, or null.")] string? Description,
    [property: Description("State of the pull request, such as Active, Completed or Abandoned, or null.")] string? Status,
    [property: Description("Whether the pull request is a draft, or null when unknown.")] bool? IsDraft,
    [property: Description("Address of the pull request page, or null.")] string? WebUrl,
    [property: Description("When Epic read these values from the provider, as an ISO 8601 time.")] DateTimeOffset ObservedAtUtc,
    [property: Description("True when the pull request is retained for review in Epic.")] bool IsLocal);

/// <summary>
/// Lets the app match reviews using complete provider identity.
/// </summary>
public sealed record PullRequestReviewReference(
    [property: Description("ID of the registered repository. Pass it as repositoryId.")] Guid RepositoryId,
    [property: Description("Provider repository and pull request reference. Pass it unchanged as identity.")] PullRequestLocatorDto Identity);
