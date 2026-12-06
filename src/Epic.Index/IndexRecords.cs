namespace Epic.Index;

/// <summary>
/// Projects the workspaces and indexes available for navigation.
/// </summary>
public sealed record IndexCatalog(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes);

/// <summary>
/// Projects the folders and completed uploads of one index without loading document content.
/// </summary>
public sealed record IndexSources(IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents);

/// <summary>
/// Identifies the registered workspace that owns indexes.
/// </summary>
public sealed record IndexWorkspace(Guid Id, string Code, string Name);

/// <summary>
/// Identifies a workspace-relative index.
/// </summary>
public sealed record IndexEntry(Guid WorkspaceId, string ShortKey, string Title, string Description);

/// <summary>
/// Identifies a folder within the selected index.
/// </summary>
public sealed record IndexFolder(Guid Id, Guid WorkspaceId, string IndexKey, string Name);

/// <summary>
/// Describes a completed upload without exposing storage details.
/// </summary>
public sealed record IndexDocument(string Id, Guid FolderId, string Title, string Description, long Size, string OriginalFileName);

/// <summary>
/// Identifies a pending conversation summary and its title policy.
/// </summary>
public sealed record IndexSummaryReservation(Guid RequestId, bool SuggestTitle);

/// <summary>
/// Reports whether a reservation produced a saved summary.
/// </summary>
public sealed record IndexSummaryStatus(bool Completed, string Title, string Description);

/// <summary>
/// Returns the document metadata committed for a summary request.
/// </summary>
public sealed record IndexDocumentSummary(string Title, string Description);

/// <summary>
/// Applies a validated summary while respecting the reservation's title policy.
/// </summary>
public sealed record IndexSummaryUpdate(string Description, string? SuggestedTitle)
{
    /// <summary>
    /// Preserves the current title unless the request permits a replacement.
    /// </summary>
    public string TitleFor(bool suggestTitle, string currentTitle) =>
        suggestTitle && !string.IsNullOrWhiteSpace(SuggestedTitle) ? SuggestedTitle : currentTitle;
}

/// <summary>
/// Reports a storage failure without exposing a database error to callers.
/// </summary>
public sealed class IndexStorageException(string message, Exception? inner = null) : Exception(message, inner);
