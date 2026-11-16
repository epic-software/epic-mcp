namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered excerpt and its source location.
/// </summary>
public sealed record CodeExcerptPayload(CodeLocationPayload Reference, string Text, string? Id = null);
