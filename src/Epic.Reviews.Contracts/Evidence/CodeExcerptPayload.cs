using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains an ordered excerpt and its source location.
/// </summary>
public sealed record CodeExcerptPayload(
    [property: Description("Where the excerpt is: repository key, commit, file path and lines.")] CodeLocationPayload Reference,
    [property: Description("The exact source text of the excerpt, unchanged.")] string Text,
    [property: Description("Your own short id for the excerpt, unique within this evidence, so chain-of-events steps can refer to it; null when no step refers to it.")] string? Id = null);
