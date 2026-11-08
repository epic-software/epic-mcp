using Epic.Labs.Index.Domain;

namespace Epic.Labs.Index;

/// <summary>Keeps Index use cases independent of storage and transaction details.</summary>
internal interface IIndexStore
{
    /// <summary>Reads a consistent view of destinations and uploads.</summary>
    IndexCatalog Catalog();

    /// <summary>Persists an admitted index under a registered workspace.</summary>
    void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken);

    /// <summary>Persists an admitted folder under an existing index.</summary>
    void CreateFolder(Guid workspaceId, string shortKey, Folder folder);

    /// <summary>Commits metadata and bytes together, returning false only on a document ID collision.</summary>
    bool TryUpload(Guid workspaceId, string shortKey, Guid folderId, MarkdownDocument document, byte[] bytes, CancellationToken cancellationToken);

    /// <summary>Reads the verified bytes of a document scoped to the selected index.</summary>
    byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id);

    /// <summary>Reads the verified bytes tied to an active summary request.</summary>
    byte[] ReadSummarySource(Guid requestId);

    /// <summary>Replaces a document's previous request with a new reservation.</summary>
    void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation);

    /// <summary>Reads the current status of a summary request.</summary>
    IndexSummaryStatus SummaryStatus(Guid requestId);

    /// <summary>Completes a request atomically or returns its previously committed summary.</summary>
    IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update);
}

/// <summary>Projects the workspace destinations and their completed uploads.</summary>
internal sealed record IndexCatalog(IReadOnlyList<IndexWorkspace> Workspaces, IReadOnlyList<IndexEntry> Indexes,
    IReadOnlyList<IndexFolder> Folders, IReadOnlyList<IndexDocument> Documents);

/// <summary>Identifies the registered workspace that owns indexes.</summary>
internal sealed record IndexWorkspace(Guid Id, string Code, string Name);

/// <summary>Identifies a workspace-relative index.</summary>
internal sealed record IndexEntry(Guid WorkspaceId, string ShortKey, string Title, string Description);

/// <summary>Identifies a folder within the selected index.</summary>
internal sealed record IndexFolder(Guid Id, Guid WorkspaceId, string IndexKey, string Name);

/// <summary>Describes a completed upload without exposing storage details.</summary>
internal sealed record IndexDocument(string Id, Guid FolderId, string Title, string Description, long Size, string OriginalFileName);

/// <summary>Identifies a pending conversation summary and its title policy.</summary>
internal sealed record IndexSummaryReservation(Guid RequestId, bool SuggestTitle);

/// <summary>Reports whether a reservation produced a saved summary.</summary>
internal sealed record IndexSummaryStatus(bool Completed, string Title, string Description);

/// <summary>Returns the document metadata committed for a summary request.</summary>
internal sealed record IndexDocumentSummary(string Title, string Description);

/// <summary>Applies a validated summary while respecting the reservation's title policy.</summary>
internal sealed record IndexSummaryUpdate(string Description, string? SuggestedTitle)
{
    /// <summary>Preserves the current title unless the request permits a replacement.</summary>
    internal string TitleFor(bool suggestTitle, string currentTitle) =>
        suggestTitle && !string.IsNullOrWhiteSpace(SuggestedTitle) ? SuggestedTitle : currentTitle;
}

/// <summary>Reports a storage failure without exposing a database error to callers.</summary>
internal sealed class IndexStorageException(string message, Exception? inner = null) : Exception(message, inner);
