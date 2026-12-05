using System.ComponentModel;

namespace Epic.Reviews.Contracts.Evidence;

/// <summary>
/// Retains a source location as caller-supplied text.
/// </summary>
public sealed record CodeLocationPayload(
    [property: Description("Short key of the repository that holds the file, from workspace_catalog; its name when it has no short key.")] string RepositoryKey,
    [property: Description("Full Git commit SHA the location refers to.")] string Commit,
    [property: Description("File path relative to the repository root, with forward slashes.")] string Path,
    [property: Description("Line range in that file, such as 12-18 or 42; null for the whole file.")] string? Lines = null);
