using System.ComponentModel;
using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns an annotation owned by the containing Finding.
/// </summary>
public sealed record FindingNoteResponse(
    [property: Description("ID of the note.")] string Id,
    [property: Description("Text of the note.")] string Body,
    [property: Description("When the note was added, as an ISO 8601 time.")] DateTimeOffset CreatedAt,
    [property: Description("When the note last changed, as an ISO 8601 time.")] DateTimeOffset UpdatedAt,
    [property: Description("The code location the note is attached to, or null.")] CodeLocationPayload? Placement);
