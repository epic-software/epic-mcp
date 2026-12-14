using Epic.Mcp;

namespace Epic.Index;

/// <summary>
/// Projects the workspaces and indexes available for navigation.
/// </summary>
/// <param name="Workspaces">Workspaces that can hold indexes, including workspaces without an index, by name.</param>
/// <param name="Indexes">Every index of those workspaces, by title.</param>
public sealed record IndexCatalog(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes);

/// <summary>
/// Projects the folders and completed uploads of one index without loading document content.
/// </summary>
/// <param name="Folders">Folders of the index, by name.</param>
/// <param name="Documents">Uploaded documents of the index with their current metadata, by title.</param>
public sealed record IndexSources(IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents);

/// <summary>
/// Identifies the registered workspace that owns indexes.
/// </summary>
/// <param name="Id">Workspace ID.</param>
/// <param name="Code">Short code of the workspace.</param>
/// <param name="Name">Display name of the workspace.</param>
public sealed record IndexWorkspace(Guid Id, string Code, string Name)
{
    /// <summary>
    /// Orders a complete list as a local read gives it, also after a paged remote read: by name, then by ID.
    /// </summary>
    /// <remarks>
    /// Texts are compared by ordinal, as <see cref="DossierEntry.InTitleOrder"/> compares them, and an ID sorts as
    /// the text of its canonical lowercase form. A local database that compares the UTF-8 bytes of a text puts a
    /// character outside the Basic Multilingual Plane after the characters from U+E000 to U+FFFF; this order puts it
    /// before them.
    /// </remarks>
    public static IndexWorkspace[] InNameOrder(IEnumerable<IndexWorkspace> workspaces) =>
        [.. workspaces.OrderBy(static workspace => workspace.Name, StringComparer.Ordinal).ThenBy(static workspace => workspace.Id)];
}

/// <summary>
/// Identifies a workspace-relative index.
/// </summary>
/// <param name="WorkspaceId">ID of the workspace that owns the index.</param>
/// <param name="ShortKey">Key of the index within its workspace.</param>
/// <param name="Title">Display title of the index.</param>
/// <param name="Description">What the index collects; empty when none was given.</param>
public sealed record IndexEntry(Guid WorkspaceId, string ShortKey, string Title, string Description)
{
    /// <summary>
    /// Orders a complete list as a local read gives it, also after a paged remote read: by title, then by key, then by
    /// the ID of the workspace.
    /// </summary>
    /// <remarks>
    /// Texts are compared by ordinal, as <see cref="DossierEntry.InTitleOrder"/> compares them, and an ID sorts as
    /// the text of its canonical lowercase form. A local database that compares the UTF-8 bytes of a text puts a
    /// character outside the Basic Multilingual Plane after the characters from U+E000 to U+FFFF; this order puts it
    /// before them. A local read orders by title and key alone, so for two indexes of one title and one key in two
    /// workspaces only this order names which comes first.
    /// </remarks>
    public static IndexEntry[] InTitleOrder(IEnumerable<IndexEntry> indexes) =>
        [.. indexes.OrderBy(static index => index.Title, StringComparer.Ordinal).ThenBy(static index => index.ShortKey, StringComparer.Ordinal)
            .ThenBy(static index => index.WorkspaceId)];
}

/// <summary>
/// Identifies a folder within the selected index.
/// </summary>
/// <param name="Id">Folder ID.</param>
/// <param name="WorkspaceId">ID of the workspace that owns the index.</param>
/// <param name="IndexKey">Key of the index that holds the folder.</param>
/// <param name="Name">Name of the folder, unique in the index without regard to case.</param>
public sealed record IndexFolder(Guid Id, Guid WorkspaceId, string IndexKey, string Name)
{
    /// <summary>
    /// Orders a complete list as a local read gives it, also after a paged remote read: by name, then by ID.
    /// </summary>
    /// <remarks>
    /// Texts are compared by ordinal, as <see cref="DossierEntry.InTitleOrder"/> compares them, and an ID sorts as
    /// the text of its canonical lowercase form. A local database that compares the UTF-8 bytes of a text puts a
    /// character outside the Basic Multilingual Plane after the characters from U+E000 to U+FFFF; this order puts it
    /// before them.
    /// </remarks>
    public static IndexFolder[] InNameOrder(IEnumerable<IndexFolder> folders) =>
        [.. folders.OrderBy(static folder => folder.Name, StringComparer.Ordinal).ThenBy(static folder => folder.Id)];
}

/// <summary>
/// Describes a completed upload without exposing storage details.
/// </summary>
/// <param name="Id">Document ID, eight lowercase characters.</param>
/// <param name="FolderId">ID of the folder that holds the document.</param>
/// <param name="Title">Current title of the document.</param>
/// <param name="Description">Current description of the document; empty when none is set.</param>
/// <param name="Size">Size of the uploaded file in bytes.</param>
/// <param name="OriginalFileName">Filename the document was uploaded with.</param>
public sealed record IndexDocument(
    string Id,
    Guid FolderId,
    string Title,
    string Description,
    long Size,
    string OriginalFileName)
{
    /// <summary>
    /// Orders a complete list as a local read gives it, also after a paged remote read: by title, then by ID.
    /// </summary>
    /// <remarks>
    /// Texts are compared by ordinal, as <see cref="DossierEntry.InTitleOrder"/> compares them. A local database that
    /// compares the UTF-8 bytes of a text puts a character outside the Basic Multilingual Plane after the characters
    /// from U+E000 to U+FFFF; this order puts it before them.
    /// </remarks>
    public static IndexDocument[] InTitleOrder(IEnumerable<IndexDocument> documents) =>
        [.. documents.OrderBy(static document => document.Title, StringComparer.Ordinal).ThenBy(static document => document.Id, StringComparer.Ordinal)];
}

/// <summary>
/// Identifies a pending conversation summary and its title policy.
/// </summary>
/// <param name="RequestId">Summary request ID.</param>
/// <param name="SuggestTitle">True when the saved summary may also replace the document title.</param>
public sealed record IndexSummaryReservation(Guid RequestId, bool SuggestTitle);

/// <summary>
/// Reports whether a reservation produced a saved summary.
/// </summary>
/// <param name="Completed">True once a summary was saved for the request.</param>
/// <param name="Title">Current title of the document.</param>
/// <param name="Description">Current description of the document; the saved summary once the request is completed.</param>
public sealed record IndexSummaryStatus(bool Completed, string Title, string Description);

/// <summary>
/// Returns the document metadata committed for a summary request.
/// </summary>
/// <param name="Title">Title of the document after the save.</param>
/// <param name="Description">Description of the document after the save: the saved summary.</param>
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
public class IndexStorageException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>
    /// Gets the cause when a caller can use it without repeating advice that applies only to one request.
    /// </summary>
    public IndexStorageFailureReason Reason { get; init; }

    /// <summary>
    /// Gets what the keeper of the data stated about the write that failed, or <see langword="null"/> when it stated
    /// nothing or the operation was a read.
    /// </summary>
    /// <remarks>
    /// Set it only to what the keeper itself said. <see cref="WriteOutcome.NotCommitted"/> settles an earlier send of
    /// the same write too, which nobody can derive from the failure of this attempt.
    /// </remarks>
    public WriteOutcome? WriteOutcome { get; init; }
}

/// <summary>
/// Reports that the storage asked the caller to slow down, and for how long when it said so.
/// </summary>
/// <remarks>
/// Raised by a storage that is reached over a network. The request did not run, so nothing committed.
/// </remarks>
/// <param name="message">Caller-readable statement that the storage throttled the request.</param>
/// <param name="retryAfter">How long the storage asked the caller to wait, or <see langword="null"/> when it named no time.</param>
/// <param name="inner">The lower-level failure, when there is one.</param>
public sealed class IndexThrottledException(string message, TimeSpan? retryAfter = null, Exception? inner = null)
    : IndexStorageException(message, inner)
{
    /// <summary>
    /// Gets how long the storage asked the caller to wait, or <see langword="null"/> when it named no time.
    /// </summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

/// <summary>
/// Identifies a commit that requires readback or exact replay to confirm.
/// </summary>
public sealed class IndexCommitUnknownException(string message, Exception inner) : IndexStorageException(message, inner);
