using System.ComponentModel;

namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Pins source coordinates so an annotation cannot silently move to another revision.
/// </summary>
public sealed record CommentAnchorDto
{
    /// <summary>
    /// Keeps the path relative to the repository rather than the host filesystem.
    /// </summary>
    [Description("File path relative to the repository root, as in the cited code excerpt.")]
    public string Path { get; }
    /// <summary>
    /// Preserves inclusive one-based coordinates.
    /// </summary>
    [Description("First line the comment covers, counted from 1, inside the cited excerpt.")]
    public int StartLine { get; }
    /// <summary>
    /// Preserves inclusive one-based coordinates.
    /// </summary>
    [Description("Last line the comment covers, inclusive; not before startLine.")]
    public int EndLine { get; }
    /// <summary>
    /// Identifies the source revision the author actually observed.
    /// </summary>
    [Description("Full Git commit SHA of the cited excerpt, so the comment cannot move to other code.")]
    public string SourceRevision { get; }

    /// <summary>
    /// Rejects ambiguous coordinates before authentication or network access.
    /// </summary>
    public CommentAnchorDto(string path, int startLine, int endLine, string sourceRevision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRevision);
        ArgumentOutOfRangeException.ThrowIfLessThan(startLine, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(endLine, startLine);
        Path = path.TrimStart('/');
        StartLine = startLine;
        EndLine = endLine;
        SourceRevision = sourceRevision;
    }
}
