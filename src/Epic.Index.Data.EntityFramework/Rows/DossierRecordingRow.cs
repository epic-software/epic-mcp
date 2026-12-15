namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Reserves a recording identity within its owning dossier.
/// </summary>
internal sealed class DossierRecordingRow
{
    /// <summary>
    /// The identity of the page, independent of its revisions.
    /// </summary>
    public required Guid RecordingId { get; init; }

    /// <summary>
    /// The dossier that owns the page.
    /// </summary>
    public required Guid DossierRowId { get; init; }

    /// <summary>
    /// The workspace of the dossier that owns the page.
    /// </summary>
    public required Guid WorkspaceId { get; init; }
}
