namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Reserves a recording identity within its owning dossier.
/// </summary>
internal sealed record DossierRecordingRow(string RecordingId, string DossierId);
