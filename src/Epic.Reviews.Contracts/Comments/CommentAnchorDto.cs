namespace Epic.Reviews.Contracts.Comments;

/// <summary>
/// Pins source coordinates so an annotation cannot silently move to another revision.
/// </summary>
public sealed record CommentAnchorDto
{
    /// <summary>
    /// Keeps the path relative to the repository rather than the host filesystem.
    /// </summary>
    public string Path { get; }
    /// <summary>
    /// Preserves inclusive one-based coordinates.
    /// </summary>
    public int StartLine { get; }
    /// <summary>
    /// Preserves inclusive one-based coordinates.
    /// </summary>
    public int EndLine { get; }
    /// <summary>
    /// Identifies the source revision the author actually observed.
    /// </summary>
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
