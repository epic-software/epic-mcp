using System.ComponentModel;

namespace Epic.Index;

/// <summary>
/// Projects the workspaces and indexes available for navigation.
/// </summary>
public sealed record IndexCatalog(
    [property: Description("Workspaces that can hold indexes, including workspaces without an index.")] IReadOnlyList<IndexWorkspace> Workspaces,
    [property: Description("Every index of those workspaces, by title.")] IReadOnlyList<IndexEntry> Indexes);

/// <summary>
/// Projects the folders and completed uploads of one index without loading document content.
/// </summary>
public sealed record IndexSources(
    [property: Description("Folders of the index, by name.")] IReadOnlyList<IndexFolder> Folders,
    [property: Description("Uploaded documents of the index with their current metadata, by title. Content is read with index_document_read.")] IReadOnlyList<IndexDocument> Documents);

/// <summary>
/// Identifies the registered workspace that owns indexes.
/// </summary>
public sealed record IndexWorkspace(
    [property: Description("Workspace ID. Pass it as workspaceId to the Index tools.")] Guid Id,
    [property: Description("Short code of the workspace.")] string Code,
    [property: Description("Display name of the workspace.")] string Name);

/// <summary>
/// Identifies a workspace-relative index.
/// </summary>
public sealed record IndexEntry(
    [property: Description("ID of the workspace that owns the index.")] Guid WorkspaceId,
    [property: Description("Key of the index within its workspace. Pass it as shortKey to the Index tools.")] string ShortKey,
    [property: Description("Display title of the index.")] string Title,
    [property: Description("What the index collects; empty when none was given.")] string Description);

/// <summary>
/// Identifies a folder within the selected index.
/// </summary>
public sealed record IndexFolder(
    [property: Description("Folder ID. Pass it as folderId to an upload.")] Guid Id,
    [property: Description("ID of the workspace that owns the index.")] Guid WorkspaceId,
    [property: Description("Key of the index that holds the folder.")] string IndexKey,
    [property: Description("Name of the folder, unique in the index without regard to case.")] string Name);

/// <summary>
/// Describes a completed upload without exposing storage details.
/// </summary>
public sealed record IndexDocument(
    [property: Description("Document ID, eight lowercase characters. Pass it as documentId to read the document.")] string Id,
    [property: Description("ID of the folder that holds the document.")] Guid FolderId,
    [property: Description("Current title of the document.")] string Title,
    [property: Description("Current description of the document; empty when none is set.")] string Description,
    [property: Description("Size of the uploaded file in bytes.")] long Size,
    [property: Description("Filename the document was uploaded with.")] string OriginalFileName);

/// <summary>
/// Identifies a pending conversation summary and its title policy.
/// </summary>
public sealed record IndexSummaryReservation(
    [property: Description("Summary request ID. Pass it as requestId to index_document_summary_read and index_document_summary_save.")] Guid RequestId,
    [property: Description("True when the saved summary may also replace the document title.")] bool SuggestTitle);

/// <summary>
/// Reports whether a reservation produced a saved summary.
/// </summary>
public sealed record IndexSummaryStatus(
    [property: Description("True once a summary was saved for the request.")] bool Completed,
    [property: Description("Current title of the document.")] string Title,
    [property: Description("Current description of the document; the saved summary once the request is completed.")] string Description);

/// <summary>
/// Returns the document metadata committed for a summary request.
/// </summary>
public sealed record IndexDocumentSummary(
    [property: Description("Title of the document after the save.")] string Title,
    [property: Description("Description of the document after the save: the saved summary.")] string Description);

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
