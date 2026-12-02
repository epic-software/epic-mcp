namespace Epic.Connectors.Ado.PullRequests;

/// <summary>
/// One changed file of a pull request.
/// </summary>
/// <param name="Path">The repository path of the file, or its original path when Azure DevOps omits the current one.</param>
/// <param name="ChangeType">The change in the SDK's own words, such as <c>Edit</c> or <c>Edit, Rename</c>.</param>
/// <param name="OriginalPath">The path before a rename, or <see langword="null"/>.</param>
internal sealed record AdoFileChange(string Path, string ChangeType, string? OriginalPath)
{
    /// <summary>
    /// Gets the number of inserted lines, or <see langword="null"/> when Azure DevOps gave no text diff.
    /// </summary>
    internal int? AddedLines { get; init; }

    /// <summary>
    /// Gets the number of replaced lines, or <see langword="null"/> when Azure DevOps gave no text diff.
    /// </summary>
    internal int? ModifiedLines { get; init; }

    /// <summary>
    /// Gets the number of removed lines, or <see langword="null"/> when Azure DevOps gave no text diff.
    /// </summary>
    internal int? RemovedLines { get; init; }
}
