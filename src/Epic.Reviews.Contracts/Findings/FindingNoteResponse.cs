using Epic.Reviews.Contracts.Evidence;

namespace Epic.Reviews.Contracts.Findings;

/// <summary>
/// Returns an annotation owned by the containing Finding.
/// </summary>
public sealed record FindingNoteResponse(string Id, string Body, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    CodeLocationPayload? Placement);
