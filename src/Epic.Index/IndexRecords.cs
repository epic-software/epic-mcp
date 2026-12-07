namespace Epic.Index;

/// <summary>
/// Projects the workspace destinations and their completed uploads.
/// </summary>
public sealed record IndexCatalog(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes,
    IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents);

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
public class IndexStorageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Identifies a commit that requires readback or exact replay to confirm.
/// </summary>
public sealed class IndexCommitUnknownException(string message, Exception inner) : IndexStorageException(message, inner);
