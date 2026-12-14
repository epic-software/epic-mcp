namespace Epic.Index.Data.EntityFramework.Rows;

/// <summary>
/// Ties an agent request to the exact document selected by the user.
/// </summary>
internal sealed class IndexSummaryRequestRow
{
    /// <summary>
    /// The workspace of the index that holds the document.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The key of the index that holds the document.
    /// </summary>
    public required string IndexKey { get; init; }

    /// <summary>
    /// The document the summary is reserved for. A document has one reservation row.
    /// </summary>
    public required string DocumentId { get; init; }

    /// <summary>
    /// The identity of the current reservation. A new reservation for the document replaces it.
    /// </summary>
    public required Guid RequestId { get; init; }

    /// <summary>
    /// Whether the summary may replace the title of the document.
    /// </summary>
    public required bool SuggestTitle { get; init; }

    /// <summary>
    /// Whether the reservation produced a saved summary.
    /// </summary>
    public required bool Completed { get; init; }

    /// <summary>
    /// The document the summary is reserved for. For queries only: a row that a query returns does not carry it.
    /// </summary>
    public IndexDocumentRow Document { get; init; } = null!;
}
