namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered excerpt and its source location.
/// </summary>
/// <param name="Reference">Where the excerpt is: repository key, commit, file path and lines.</param>
/// <param name="Text">The exact source text of the excerpt, unchanged.</param>
/// <param name="Id">Your own short id for the excerpt, unique within this evidence, so chain-of-events steps can refer to it; null when no step refers to it.</param>
public sealed record CodeExcerptPayload(CodeLocationPayload Reference, string Text, string? Id = null);
