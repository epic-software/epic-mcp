using System.Text.Json.Serialization;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Exposes the validated state and both pinned artifacts.
/// </summary>
public sealed record FindingDetailResponse(string OwnerReference, string Origin, string? SourceFlagId,
    DateTimeOffset UpdatedAt, FindingRevisionResponse InitialRevision, FindingRevisionResponse CurrentRevision, FindingNoteResponse[] Notes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PullRequestPayload? PullRequest = null);
