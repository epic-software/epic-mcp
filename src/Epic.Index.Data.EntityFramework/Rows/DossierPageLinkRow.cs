namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Pins ordered page membership and optional parent identity within a saved composition.
/// </summary>
internal sealed class DossierPageLinkRow
{
    /// <summary>
    /// The saved composition that pins the subpage.
    /// </summary>
    public required Guid RevisionRowId { get; init; }

    /// <summary>
    /// The place of the subpage in the saved order, starting at 0.
    /// </summary>
    public required int Position { get; init; }

    /// <summary>
    /// The dossier that owns the composition and the page.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// The page revision the composition pins at this place.
    /// </summary>
    public required Guid RecordingRevisionId { get; init; }

    /// <summary>
    /// The reading guidance for the subpage.
    /// </summary>
    public required string WhenToRead { get; init; }

    /// <summary>
    /// The page the subpage sits under, or null at the root of the dossier.
    /// </summary>
    public required Guid? ParentPageId { get; init; }

    /// <summary>
    /// The page revision pinned at this place. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public DossierRecordingRevisionRow Page { get; init; } = null!;
}
