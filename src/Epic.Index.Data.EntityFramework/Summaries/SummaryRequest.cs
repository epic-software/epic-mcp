namespace Epic.Index.Data.EntityFramework.Summaries;

/// <summary>
/// Holds a summary reservation together with the current metadata of its document.
/// </summary>
/// <param name="WorkspaceId">The workspace of the index that holds the document.</param>
/// <param name="IndexKey">The key of the index that holds the document.</param>
/// <param name="DocumentId">The document the summary is reserved for.</param>
/// <param name="SuggestTitle">Whether the summary may replace the title of the document.</param>
/// <param name="Completed">Whether the reservation produced a saved summary.</param>
/// <param name="Title">The current title of the document.</param>
/// <param name="Description">The current description of the document.</param>
public sealed record SummaryRequest(Guid WorkspaceId, string IndexKey, string DocumentId,
    bool SuggestTitle, bool Completed, string Title, string Description);
