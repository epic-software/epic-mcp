namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Keeps document lists independent of stored Markdown bytes.
/// </summary>
internal sealed record IndexDocumentRow(string WorkspaceId, string IndexKey, string DocumentId, string FolderId,
    string OriginalFileName, string FileNameKey, string Title, string Description, long Size, string Digest);
