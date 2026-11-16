namespace Epic.Index.Data.Sql.Rows;

/// <summary>
/// Ties an agent request to the exact document selected by the user.
/// </summary>
internal sealed record IndexSummaryRequestRow(string WorkspaceId, string IndexKey, string DocumentId,
    string RequestId, bool SuggestTitle, bool Completed);
