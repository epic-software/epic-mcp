namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains a source location as caller-supplied text.
/// </summary>
/// <param name="RepositoryKey">Short key of the repository that holds the file; its name when it has no short key.</param>
/// <param name="Commit">Full Git commit SHA the location refers to.</param>
/// <param name="Path">File path relative to the repository root, with forward slashes.</param>
/// <param name="Lines">Line range in that file, such as 12-18 or 42; null for the whole file.</param>
public sealed record CodeLocationPayload(string RepositoryKey, string Commit, string Path, string? Lines = null);
