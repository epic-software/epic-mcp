namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains a source location as caller-supplied text.
/// </summary>
public sealed record CodeLocationPayload(string RepositoryKey, string Commit, string Path, string? Lines = null);
