using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Exposes the validated state and both pinned artifacts.
/// </summary>
/// <param name="OwnerReference">Opaque key of the owner the Finding belongs to.</param>
/// <param name="Origin">How the Finding came to be: direct for a registration, accepted_flag for an accepted Flag.</param>
/// <param name="SourceFlagId">ID of the Flag the Finding was accepted from, or null.</param>
/// <param name="UpdatedAt">When the Finding last changed, as an ISO 8601 time.</param>
/// <param name="InitialRevision">The evidence revision the Finding was registered with.</param>
/// <param name="CurrentRevision">The latest evidence revision.</param>
/// <param name="Notes">Notes added to the Finding, oldest first.</param>
/// <param name="PullRequest">The pull request the Finding was found in; absent when there is none.</param>
public sealed record FindingDetailResponse(
    string OwnerReference,
    string Origin,
    string? SourceFlagId,
    DateTimeOffset UpdatedAt,
    FindingRevisionResponse InitialRevision,
    FindingRevisionResponse CurrentRevision,
    FindingNoteResponse[] Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PullRequestPayload? PullRequest = null);
