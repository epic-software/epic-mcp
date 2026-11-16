namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Stores unexpanded Markdown and serialized UTF-16 embed placements as an immutable page revision.
/// </summary>
internal sealed record DossierRecordingRevisionRow(string DossierId, string RecordingRevisionId, string RecordingId, string Title,
    string Markdown, string Embeds, DateTimeOffset CreatedAtUtc);
