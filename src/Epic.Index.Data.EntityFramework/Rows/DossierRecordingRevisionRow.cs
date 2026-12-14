namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Stores unexpanded Markdown and serialized UTF-16 embed placements as an immutable page revision.
/// </summary>
internal sealed class DossierRecordingRevisionRow
{
    /// <summary>
    /// The dossier that owns the page.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// The identity of this revision of the page.
    /// </summary>
    public required Guid RecordingRevisionId { get; init; }

    /// <summary>
    /// The page this is a revision of.
    /// </summary>
    public required Guid RecordingId { get; init; }

    /// <summary>
    /// The title of the page in this revision.
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// The unexpanded Markdown of the page.
    /// </summary>
    public required string Markdown { get; init; }

    /// <summary>
    /// The statement placements of the page, as a stored document. Offsets count UTF-16 code units.
    /// </summary>
    public required string Embeds { get; init; }

    /// <summary>
    /// The time of the save that created the revision.
    /// </summary>
    public required DateTimeOffset CreatedAtUtc { get; init; }
}
