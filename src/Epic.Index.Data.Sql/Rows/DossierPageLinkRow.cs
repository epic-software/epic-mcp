namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Pins ordered page membership and optional parent identity within a saved composition.
/// </summary>
internal sealed record DossierPageLinkRow(string RevisionId, int Position, string DossierId, string RecordingRevisionId,
    string WhenToRead, string? ParentPageId);
