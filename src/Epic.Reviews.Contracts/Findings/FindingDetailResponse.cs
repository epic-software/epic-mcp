using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Exposes the validated state and both pinned artifacts.
/// </summary>
public sealed record FindingDetailResponse(
    [property: Description("Opaque key of the owner the Finding belongs to.")] string OwnerReference,
    [property: Description("How the Finding came to be: direct for a registration, accepted_flag for an accepted Flag.")] string Origin,
    [property: Description("ID of the Flag the Finding was accepted from, or null.")] string? SourceFlagId,
    [property: Description("When the Finding last changed, as an ISO 8601 time.")] DateTimeOffset UpdatedAt,
    [property: Description("The evidence revision the Finding was registered with.")] FindingRevisionResponse InitialRevision,
    [property: Description("The latest evidence revision.")] FindingRevisionResponse CurrentRevision,
    [property: Description("Notes added to the Finding, oldest first.")] FindingNoteResponse[] Notes,
    [property: Description("The pull request the Finding was found in; absent when there is none.")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PullRequestPayload? PullRequest = null);
