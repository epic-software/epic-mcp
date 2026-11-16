namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Retains a case-insensitive folder name inside an index.
/// </summary>
internal sealed record IndexFolderRow(string FolderId, string WorkspaceId, string IndexKey, string Name, string NameKey);
