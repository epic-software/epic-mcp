using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns an annotation owned by the containing Finding.
/// </summary>
/// <param name="Id">ID of the note.</param>
/// <param name="Body">Text of the note.</param>
/// <param name="CreatedAt">When the note was added, as an ISO 8601 time.</param>
/// <param name="UpdatedAt">When the note last changed, as an ISO 8601 time.</param>
/// <param name="Placement">The code location the note is attached to, or null.</param>
public sealed record FindingNoteResponse(
    string Id,
    string Body,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    CodeLocationPayload? Placement);
