namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered citation and its optional captures.
/// </summary>
public sealed record CitationPayload(string Reference, string? Description = null, CapturePayload[]? Captures = null);
