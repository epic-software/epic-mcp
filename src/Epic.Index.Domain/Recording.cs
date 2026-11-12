using System.Collections.Immutable;

namespace Epic.Index.Domain;

/// <summary>
/// Keeps a piece of writing identifiable while its Markdown and statement embeds change.
/// </summary>
public sealed class Recording
{
    /// <summary>
    /// Identifies the same piece of writing across edits.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Identifies the dossier that owns the recording.
    /// </summary>
    public Guid DossierId { get; }

    /// <summary>
    /// Preserves when the recording was first saved.
    /// </summary>
    public DateTimeOffset CreatedAt => Revisions[0].CreatedAt;

    /// <summary>
    /// Preserves each saved version for comparison and retrieval.
    /// </summary>
    public ImmutableList<RecordingRevision> Revisions { get; }

    /// <summary>
    /// Supplies the Markdown and embeds for the current view.
    /// </summary>
    public RecordingRevision CurrentRevision => Revisions[^1];

    private Recording(Guid id, Guid dossierId, ImmutableList<RecordingRevision> revisions)
    {
        Id = id;
        DossierId = dossierId;
        Revisions = revisions;
    }

    /// <summary>
    /// Starts a recording with or without cited statements.
    /// </summary>
    /// <param name="dossier">The non-null dossier that owns this recording.</param>
    /// <param name="title">A nonblank title.</param>
    /// <param name="content">Non-null Markdown, retained verbatim; empty content is allowed.</param>
    /// <param name="createdAt">The caller-supplied save time, including its UTC offset.</param>
    /// <param name="statementEmbeds">Ordered placements in this dossier, or null for no placements.</param>
    /// <returns>A new recording containing its first immutable revision.</returns>
    /// <exception cref="ArgumentNullException">The dossier, title or content is null.</exception>
    /// <exception cref="ArgumentException">The title is blank or a placement violates <see cref="RecordingRevision"/> rules.</exception>
    public static Recording Create(Dossier dossier, string title, string content, DateTimeOffset createdAt,
        IEnumerable<StatementEmbed>? statementEmbeds = null)
    {
        ArgumentNullException.ThrowIfNull(dossier);
        var revision = new RecordingRevision(dossier.Id, title, content, createdAt, statementEmbeds);
        return new Recording(Guid.NewGuid(), dossier.Id, [revision]);
    }

    /// <summary>
    /// Saves the complete Markdown and its placements together so offsets belong to one version.
    /// </summary>
    /// <param name="title">A nonblank title.</param>
    /// <param name="content">Non-null Markdown, retained verbatim.</param>
    /// <param name="createdAt">The caller-supplied save time. Monotonic ordering is not enforced.</param>
    /// <param name="statementEmbeds">The complete ordered placement set; use an empty sequence to remove all embeds.</param>
    /// <returns>A new recording with the same identity and an appended revision. The receiver is unchanged.</returns>
    /// <exception cref="ArgumentNullException">The title, content or placement sequence is null.</exception>
    /// <exception cref="ArgumentException">The title is blank or a placement violates <see cref="RecordingRevision"/> rules.</exception>
    public Recording Revise(string title, string content, DateTimeOffset createdAt,
        IEnumerable<StatementEmbed> statementEmbeds)
    {
        ArgumentNullException.ThrowIfNull(statementEmbeds);
        var revision = new RecordingRevision(DossierId, title, content, createdAt, statementEmbeds);
        return new Recording(Id, DossierId, Revisions.Add(revision));
    }
}
