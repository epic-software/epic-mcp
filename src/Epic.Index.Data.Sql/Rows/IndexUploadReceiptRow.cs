namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Retains the original result so later summary edits cannot change an upload replay.
/// </summary>
internal sealed record IndexUploadReceiptRow(string UploadId, string WorkspaceId, string IndexKey, string DocumentId,
    string RequestHash, string ReceiptJson);
