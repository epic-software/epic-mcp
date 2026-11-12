using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps the prose and its statement placements in the same saved snapshot.
/// </summary>
/// <remarks>
/// Placements must belong to this dossier and have nondecreasing UTF-16 offsets from zero through
/// <see cref="string.Length"/> of the content, inclusive. Equal offsets preserve input order.
/// An offset cannot split a surrogate pair or CRLF sequence. Input collections are copied.
/// Timestamps are supplied by callers and are not checked for chronological order.
/// </remarks>
public sealed class RecordingRevision
{
    /// <summary>
    /// Identifies the exact version of the recording.
    /// </summary>
    public Guid RevisionId { get; } = Guid.NewGuid();

    /// <summary>
    /// Gives the saved piece a label for retrieval.
    /// </summary>
    public string Title { get; }

    /// <summary>
    /// Preserves the authored Markdown without duplicating embedded claims.
    /// </summary>
    public string Content { get; }

    /// <summary>
    /// Records when this version was saved.
    /// </summary>
    public DateTimeOffset CreatedAt { get; }

    /// <summary>
    /// Keeps embeds in reading order, including adjacent embeds at the same position.
    /// </summary>
    public ImmutableArray<StatementEmbed> StatementEmbeds { get; }

    /// <summary>
    /// Rejects placements that cannot belong to this Markdown snapshot or dossier.
    /// </summary>
    internal RecordingRevision(Guid dossierId, string title, string content, DateTimeOffset createdAt,
        IEnumerable<StatementEmbed>? statementEmbeds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(content);
        StatementEmbeds = statementEmbeds?.ToImmutableArray() ?? [];

        var previousOffset = 0;
        foreach (var embed in StatementEmbeds)
        {
            if (embed is null || embed.DossierId != dossierId)
                throw new ArgumentException("Every embed must reference a statement in this dossier.", nameof(statementEmbeds));

            var offset = embed.MarkdownOffset;
            if (offset < previousOffset || offset > content.Length)
                throw new ArgumentException("Embed offsets must be in Markdown bounds and reading order.", nameof(statementEmbeds));

            if (offset > 0 && offset < content.Length &&
                ((char.IsHighSurrogate(content[offset - 1]) && char.IsLowSurrogate(content[offset])) ||
                 (content[offset - 1] == '\r' && content[offset] == '\n')))
                throw new ArgumentException("An embed cannot split a surrogate pair or a CRLF line ending.", nameof(statementEmbeds));

            previousOffset = offset;
        }

        Title = title;
        Content = content;
        CreatedAt = createdAt;
    }
}
