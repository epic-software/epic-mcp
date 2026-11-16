namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Identifies an index within its owning workspace.
/// </summary>
internal sealed record IndexRow(string WorkspaceId, string IndexKey, string Title, string Description);
