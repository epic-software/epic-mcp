namespace Epic.Index.Domain;

/// <summary>
/// Places a specific statement revision within a recording's Markdown.
/// </summary>
public sealed record StatementEmbed
{
    /// <summary>
    /// Identifies the scope shared by the recording and the statement.
    /// </summary>
    public Guid DossierId { get; }

    /// <summary>
    /// Identifies the statement that supplies the claim.
    /// </summary>
    public Guid StatementId { get; }

    /// <summary>
    /// Pins the wording and source references used at this placement.
    /// </summary>
    public Guid RevisionId { get; }

    /// <summary>
    /// Gives the zero-based UTF-16 insertion offset into the unmodified Markdown. The end is a valid offset.
    /// </summary>
    public int MarkdownOffset { get; }

    /// <summary>
    /// Pins an existing revision at a position in the recording.
    /// </summary>
    /// <param name="revision">The non-null statement revision to pin.</param>
    /// <param name="markdownOffset">A nonnegative UTF-16 insertion offset. Recording admission checks the upper bound and boundaries.</param>
    /// <exception cref="ArgumentNullException"><paramref name="revision"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="markdownOffset"/> is negative.</exception>
    public StatementEmbed(StatementRevision revision, int markdownOffset)
    {
        ArgumentNullException.ThrowIfNull(revision);
        ArgumentOutOfRangeException.ThrowIfNegative(markdownOffset);
        DossierId = revision.DossierId;
        StatementId = revision.StatementId;
        RevisionId = revision.RevisionId;
        MarkdownOffset = markdownOffset;
    }
}
