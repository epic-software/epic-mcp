namespace Epic.Designer.Data.EntityFramework.Rows;

/// <summary>
/// Preserves ordered code evidence under the same hosted source as its baseline.
/// </summary>
internal sealed class CodeLocationRow
{
    /// <summary>
    /// The implementation update the location is evidence for. Part of the key.
    /// </summary>
    public required Guid ImplementationUpdateId { get; init; }

    /// <summary>
    /// The position of the location among those of its update, from zero. Part of the key.
    /// </summary>
    public required int Position { get; init; }

    /// <summary>
    /// The Git repository source that holds the file, the same as that of the baseline.
    /// </summary>
    public required Guid GitRepositorySourceId { get; init; }

    /// <summary>
    /// The path of the file relative to the root of the repository.
    /// </summary>
    public required string RelativePath { get; init; }

    /// <summary>
    /// The first line of the selection, from one.
    /// </summary>
    public required int StartLine { get; init; }

    /// <summary>
    /// The last line of the selection, never before the first line.
    /// </summary>
    public required int EndLine { get; init; }

    /// <summary>
    /// The text of the selected lines as they were inspected, or null when it was left out on recording or removed later.
    /// </summary>
    public required string? Excerpt { get; init; }

    /// <summary>
    /// The commit that last changed the file.
    /// </summary>
    public required string LastChangedCommit { get; init; }

    /// <summary>
    /// The explanation of how the selection implements the requirement.
    /// </summary>
    public required string Explanation { get; init; }

    /// <summary>
    /// The path of the entry inside an archive file, or null for a selection in the file itself.
    /// </summary>
    public required string? ArchiveEntryPath { get; init; }
}
