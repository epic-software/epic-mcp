namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Pins a complete composition and replay hash; a null timestamp preserves older rows without recorded times.
/// </summary>
internal sealed record DossierRevisionRow(string RevisionId, string DossierId, string MainRecordingRevisionId, int Sequence,
    string Title, string Description, string ExecutiveSummary, string RequestHash, DateTimeOffset? CreatedAtUtc);
