using System.Collections.Immutable;

namespace Epic.Labs.Index.Domain;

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
    public Recording Revise(string title, string content, DateTimeOffset createdAt,
        IEnumerable<StatementEmbed> statementEmbeds)
    {
        ArgumentNullException.ThrowIfNull(statementEmbeds);
        var revision = new RecordingRevision(DossierId, title, content, createdAt, statementEmbeds);
        return new Recording(Id, DossierId, Revisions.Add(revision));
    }
}
