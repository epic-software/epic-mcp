using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Modules.Index.Paging;
using Epic.Modules.Index.Results;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Exposes document operations to the Epic SPA and calling agent through the existing MCP connection.
/// </summary>
/// <remarks>
/// <para>
/// Operations demand their declared capability and return JSON in structured content together with the same
/// JSON as text. Authorization, argument, format, conflict and Index storage failures become error tool results
/// through <see cref="IndexToolEnvelope"/>; cancellation and programming errors propagate to the MCP SDK. Tool
/// visibility is declared by <see cref="IndexToolSurface"/>.
/// </para>
/// <para>
/// A tool that names an index takes the storage that keeps it and asks <see cref="IndexStorages"/> for the operations
/// of that storage inside its envelope, so a storage that the installation does not have is refused as invalid input.
/// A tool that takes a summary request ID and no index uses the local storage, the only one that issues such a request.
/// </para>
/// <para>
/// A tool that takes a storage names in its result the storage that answered, through <see cref="StorageNamedResult"/>.
/// A write goes through <see cref="Admit"/> first: a connected installation refuses a write that names no storage,
/// and a write for the host demands <see cref="IndexActions.Share"/> next to <see cref="IndexActions.Write"/>.
/// A write that only the local storage offers is refused for the host before that demand.
/// </para>
/// <para>
/// A tool that a model may call leads its result with the notice for third-party text when the result holds text that
/// the caller did not send in the same call: the text of a document or a dossier, and also a title, a name or a
/// description. Other people write those on a host, and a fetch copies them to this PC, so it holds for both storages.
/// A write that returns what its caller sent has no notice, and neither has a tool for the app view alone, whose
/// result no model reads.
/// </para>
/// <para>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text of a
/// method into the input schema, where a model reads it. The description attribute on a method stays the text a
/// model reads for the tool itself.
/// </para>
/// </remarks>
internal sealed partial class IndexTools(IndexStorages storages, ICapabilityAuthorization authorization, IndexReads reads,
    IndexSummaries? summaries = null)
{
    // The summary tools are offered only on a storage that serves summaries, so no offered tool reaches this without them.
    private IndexSummaries Summaries => summaries
        ?? throw new InvalidOperationException("The storage of this installation serves no summaries of documents.");

    /// <summary>
    /// Names the catalog operation used when the Index route opens.
    /// </summary>
    internal const string CatalogName = "index_catalog";

    /// <summary>
    /// Names the source listing of one index.
    /// </summary>
    internal const string SourcesName = "index_sources";

    /// <summary>
    /// Names the workspace index creation operation.
    /// </summary>
    internal const string CreateName = "index_create";

    /// <summary>
    /// Names the folder creation operation.
    /// </summary>
    internal const string FolderName = "index_folder_create";

    /// <summary>
    /// Names the upload operation.
    /// </summary>
    internal const string UploadName = "index_upload";

    /// <summary>
    /// Names the operation used to open a saved document.
    /// </summary>
    internal const string ReadName = "index_document_read";

    /// <summary>
    /// Names the app operation that reserves a document summary.
    /// </summary>
    internal const string RequestSummaryName = "index_document_summary_request";

    /// <summary>
    /// Names the conversation operation that reads a reserved summary source.
    /// </summary>
    internal const string ReadSummaryName = "index_document_summary_read";

    /// <summary>
    /// Names the app operation that observes a saved summary.
    /// </summary>
    internal const string SummaryStatusName = "index_document_summary_status";

    /// <summary>
    /// Names the operation that persists a generated description.
    /// </summary>
    internal const string SaveSummaryName = "index_document_summary_save";

    /// <summary>
    /// Reads one window of a completed document in the selected workspace and index.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="documentId">Document ID, eight lowercase characters, from index_sources or an upload receipt.</param>
    /// <param name="offset">Character position to start reading at.</param>
    /// <param name="limit">Most characters to return.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the Markdown, framed as third-party text.</returns>
    [McpServerTool(Name = ReadName, Title = "Read an Index document", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(DocumentTextResult))]
    [Description("Reads the Markdown of an uploaded Epic Index document, one part at a time. When window.nextOffset is not null, call again with that offset to read the next part. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> Read(Guid workspaceId, string shortKey, string documentId,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, () => reads.DocumentAsync(storage, workspaceId, shortKey, documentId, offset, limit, cancellationToken));

    /// <summary>
    /// Lists registered workspaces and indexes for navigation.
    /// </summary>
    /// <remarks>
    /// A storage on a host gives the list in pages. When the request carries a progress token, one notification follows
    /// each page; without a token the SDK drops the reports.
    /// </remarks>
    /// <param name="progress">Receives one report per page read; bound by the SDK to the request's progress token.</param>
    /// <param name="storage">The storage to list, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces and their indexes.</returns>
    [McpServerTool(Name = CatalogName, Title = "List workspaces and indexes", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(IndexCatalogResult))]
    [Description("Lists Epic workspaces and their knowledge indexes. Use a workspace ID and an index short key with index_sources to list folders and documents. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> Catalog(IProgress<ProgressNotificationValue> progress,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () => IndexCatalogResult.From(
            await storages.For(storage).Catalogs.CatalogAsync(new IndexListToolProgress(progress), cancellationToken)));

    /// <summary>
    /// Lists folders and current document metadata in the selected index.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="progress">Receives one report per page read; bound by the SDK to the request's progress token.</param>
    /// <param name="storage">The storage that keeps the index, or null for the installation's own.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The folders and document metadata.</returns>
    [McpServerTool(Name = SourcesName, Title = "List folders and documents of an index", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(IndexSourcesResult))]
    [Description("Lists the folders and the uploaded documents of one Epic knowledge index, with each document's ID, title, description and size. Read a document with index_document_read. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> Sources(Guid workspaceId, string shortKey, IProgress<ProgressNotificationValue> progress,
        [Description(IndexStorages.ArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        ReadAsync(storage, async () => IndexSourcesResult.From(
            await storages.For(storage).Catalogs.SourcesAsync(workspaceId, shortKey, new IndexListToolProgress(progress), cancellationToken)));

    /// <summary>
    /// Starts an index in an existing workspace.
    /// </summary>
    /// <param name="workspaceId">ID of a workspace of the storage that will keep the index, from the workspaces that index_catalog lists for that storage.</param>
    /// <param name="shortKey">Key for the new index: 1 to 20 lowercase ASCII letters, digits or hyphens, unused in the workspace.</param>
    /// <param name="title">Display title of the index; must not be blank, at most 200 characters.</param>
    /// <param name="description">What the index collects, at most 2000 characters. Omit or pass null for none.</param>
    /// <param name="storage">The storage that will keep the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new index.</returns>
    [McpServerTool(Name = CreateName, Title = "Create a knowledge index", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(IndexCreateResult))]
    [Description("Creates a knowledge index in a registered Epic workspace. Fails when the workspace already has an index with that key. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> Create(Guid workspaceId, string shortKey, string title, string? description = null,
        [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        WriteAsync(storage, async () => IndexCreateResult.From(
            await storages.For(storage).Catalogs.CreateIndexAsync(workspaceId, shortKey, title, description ?? "", cancellationToken)));

    /// <summary>
    /// Creates a flat upload destination within an index.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="name">Folder name: not blank, at most 255 characters, no surrounding spaces, no trailing period, no characters a Windows filename forbids, unused in the index without regard to case. Names that differ in Unicode form count as different.</param>
    /// <param name="storage">The storage that keeps the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>The new folder.</returns>
    [McpServerTool(Name = FolderName, Title = "Create a folder in an index", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(IndexFolder))]
    [Description("Creates a folder in an Epic knowledge index. Documents are uploaded into a folder. Fails when the index already has a folder with that name.")]
    public partial ValueTask<CallToolResult> CreateFolder(Guid workspaceId, string shortKey, string name,
        [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        WriteAsync(storage, () => storages.For(storage).Catalogs.CreateFolderAsync(workspaceId, shortKey, name, cancellationToken));

    /// <summary>
    /// Acknowledges one UTF-8 Markdown upload without presenting old metadata as current.
    /// </summary>
    /// <remarks>
    /// The content is given once: as text, which a model sends and which is stored as UTF-8 without a byte order
    /// mark, or as base64-encoded bytes, which the app sends to keep a file's original bytes, including any BOM and
    /// line endings. Both are limited to 10 MiB of stored bytes and pass the same admission rules. The filename must
    /// be a Windows-safe <c>.md</c> leaf name. Null title uses the filename stem; null description becomes empty.
    /// The result contains a durable receipt and a creation flag; read the index's sources separately for current
    /// title and description.
    /// </remarks>
    /// <param name="uploadId">New GUID that names this upload. Reuse it only to retry the identical upload; a retry returns the first receipt.</param>
    /// <param name="workspaceId">ID of the workspace that owns the index, from index_catalog.</param>
    /// <param name="shortKey">Key of the index within the workspace, from index_catalog.</param>
    /// <param name="folderId">ID of the destination folder, from index_sources or index_folder_create.</param>
    /// <param name="fileName">Filename ending in .md, at most 255 characters, unused in the folder without regard to case, with no characters a Windows filename forbids.</param>
    /// <param name="contentText">The Markdown content as text, at most 10 MiB as UTF-8. Give this or contentBase64, not both.</param>
    /// <param name="contentBase64">The file bytes, base64-encoded UTF-8 Markdown of at most 10 MiB. Give this or contentText, not both.</param>
    /// <param name="title">Document title, at most 200 characters. Omit or pass null to use the filename without .md.</param>
    /// <param name="description">Document description, at most 2000 characters. Omit or pass null for none.</param>
    /// <param name="storage">The storage that keeps the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the upload before it commits.</param>
    /// <returns>A receipt and whether this call stored the document.</returns>
    [McpServerTool(Name = UploadName, Title = "Upload a Markdown document", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(UploadResult))]
    [Description("Uploads one Markdown file to a folder of an Epic knowledge index. Pass the Markdown as contentText; contentBase64 is for the original bytes of a file. Reuse the upload ID only for an identical retry. Returns a receipt; read index_sources for current metadata.")]
    public partial ValueTask<CallToolResult> Upload(Guid uploadId, Guid workspaceId, string shortKey, Guid folderId, string fileName,
        string? contentText = null, string? contentBase64 = null, string? title = null, string? description = null,
        [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        WriteAsync(storage, () => storages.For(storage).Documents.UploadAsync(
            new(uploadId, new(workspaceId, shortKey), folderId, fileName, contentBase64, title, description, contentText), cancellationToken));

    /// <summary>
    /// Reads only the document bound to the request and requires Index read access.
    /// </summary>
    /// <param name="requestId">Summary request ID, from the Index conversation message.</param>
    /// <param name="offset">Character position to start reading at.</param>
    /// <param name="limit">Most characters to return.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>One window of the Markdown, framed as third-party text.</returns>
    [McpServerTool(Name = ReadSummaryName, Title = "Read the document of a summary request", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(DocumentTextResult))]
    [Description("Reads the stored Markdown selected for an Epic Index summary, one part at a time. Use the request ID from the Index conversation message. When window.nextOffset is not null, call again with that offset. " + ThirdPartyText.ToolDescription)]
    public partial ValueTask<CallToolResult> ReadSummary(Guid requestId,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit,
        CancellationToken cancellationToken = default) =>
        ReadAsync(async () => DocumentTextResult.Read(await Summaries.ReadSummaryAsync(requestId, cancellationToken), offset, limit));

    /// <summary>
    /// Prepares a document reference for handoff to the conversation.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace that owns the index.</param>
    /// <param name="shortKey">Key of the index within the workspace.</param>
    /// <param name="documentId">Document ID of the document to summarize.</param>
    /// <param name="suggestTitle">True to let the saved summary also replace the document title.</param>
    /// <param name="storage">The storage that keeps the index. A connected installation refuses the call without it.</param>
    /// <param name="cancellationToken">Cancels the source check before the reservation is written.</param>
    /// <returns>The reservation.</returns>
    [McpServerTool(Name = RequestSummaryName, Title = "Request a document summary", ReadOnly = false, Destructive = false, Idempotent = false,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(IndexSummaryReservation))]
    [Description("Reserves an Index summary request for a stored Markdown document. A new request replaces an earlier pending request for the same document.")]
    public partial ValueTask<CallToolResult> RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle,
        [Description(IndexStorages.WriteArgumentDescription)] IndexStorage? storage = null, CancellationToken cancellationToken = default) =>
        WriteAsync([IndexActions.Write, IndexActions.Read], storage, localOnly: true, () =>
            Summaries.RequestSummaryAsync(workspaceId, shortKey, documentId, suggestTitle, cancellationToken));

    /// <summary>
    /// Reports whether an agent completed the requested summary.
    /// </summary>
    /// <param name="requestId">Summary request ID, from index_document_summary_request.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Whether the summary was saved, with the current document metadata.</returns>
    [McpServerTool(Name = SummaryStatusName, Title = "Check a summary request", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(IndexSummaryStatus))]
    [Description("Checks whether a requested Index summary has been saved.")]
    public partial ValueTask<CallToolResult> SummaryStatus(Guid requestId, CancellationToken cancellationToken) =>
        ReadAsync(() => Summaries.SummaryStatusAsync(requestId, cancellationToken));

    /// <summary>
    /// Saves the summary against a completed document in the selected index.
    /// </summary>
    /// <remarks>
    /// Supply one to three nonblank entries, totaling at most 700 UTF-16 characters after trimming and
    /// joining with spaces. Suggested titles are limited to 150 UTF-16 characters. A completed reservation
    /// returns its original saved metadata; a superseded reservation is rejected.
    /// </remarks>
    /// <param name="requestId">Summary request ID, from the Index conversation message.</param>
    /// <param name="sentences">One to three summary sentences; together at most 700 characters after trimming and joining with spaces.</param>
    /// <param name="suggestedTitle">A short document title of at most 150 characters, only when the request asks for one. Omit or pass null otherwise.</param>
    /// <returns>The document title and description after the save.</returns>
    [McpServerTool(Name = SaveSummaryName, Title = "Save a document summary", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false,
        UseStructuredContent = true, OutputSchemaType = typeof(SavedSummaryResult))]
    [Description("Completes a pending Epic Index summary request with one to three short summary sentences, which replace the document description. Use the request ID from the Index conversation message. Supply a suggested title only when requested; it replaces the document title. " + ThirdPartyText.ToolDescription)]
    public partial CallToolResult SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle = null) =>
        RunWrite(() => SavedSummaryResult.From(Summaries.SaveSummary(requestId, sentences, suggestedTitle)));

    // A tool that takes a request ID and no index names no storage, so its result names none either.
    private CallToolResult RunWrite<T>(Func<T> operation) =>
        IndexToolEnvelope.Instance.Run(authorization, [IndexActions.Write], writes: true, operation);

    private ValueTask<CallToolResult> WriteAsync<T>(IndexStorage? storage, Func<Task<T>> operation) =>
        WriteAsync([IndexActions.Write], storage, localOnly: false, operation);

    private ValueTask<CallToolResult> WriteAsync<T>(string[] actions, IndexStorage? storage, bool localOnly, Func<Task<T>> operation) =>
        IndexToolEnvelope.WriteByStorage.RunAsync(authorization, actions, writes: true, async () =>
        {
            IndexStorage written = Admit(storage, localOnly);
            return StorageNamedResult.Ok(await operation(), written);
        });

    private ValueTask<CallToolResult> ReadAsync<T>(Func<Task<T>> operation) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read], writes: false, async () => ToolResults.Ok(await operation()));

    private ValueTask<CallToolResult> ReadAsync<T>(IndexStorage? storage, Func<Task<T>> operation) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Read], writes: false, async () =>
        {
            IndexStorage read = storages.OfRead(storage);
            return StorageNamedResult.Ok(await operation(), read);
        });

    /// <summary>
    /// Lets a write through to the storage that its call names.
    /// </summary>
    /// <remarks>
    /// Called inside the envelope of the tool, after the envelope has demanded <see cref="IndexActions.Write"/>, so a
    /// refusal is classified like every other one. A write for the host also demands <see cref="IndexActions.Share"/>:
    /// the installation may leave that action out, and the host program gives it a budget of its own. A write of an
    /// operation that only the local storage offers, a summary request, is refused for the host before that demand, so
    /// a refusal that could never reach the host does not draw on the budget for writes to it. A dossier write asks
    /// what the host offers before it comes here, for the same reason, and asks nothing once that budget is spent.
    /// </remarks>
    /// <param name="storage">The storage that the call names, or <see langword="null"/> when it names none.</param>
    /// <param name="localOnly"><see langword="true"/> when only the local storage offers the operation.</param>
    /// <returns>The storage that the write goes to.</returns>
    /// <exception cref="IndexRuleException">
    /// The call names a storage that this installation does not have, it names none on a connected installation, or
    /// it names the connected storage for an operation that only the local storage offers.
    /// </exception>
    /// <exception cref="CapabilityDeniedException">The write is for the host and the installation does not allow that.</exception>
    private IndexStorage Admit(IndexStorage? storage, bool localOnly = false)
    {
        IndexStorage written = localOnly ? storages.OfLocalOnlyWrite(storage) : storages.OfWrite(storage);
        if (written == IndexStorage.Connected)
        {
            authorization.Demand(IndexActions.Share);
        }

        return written;
    }
}
