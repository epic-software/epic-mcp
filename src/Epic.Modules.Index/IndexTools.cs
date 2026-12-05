using System.ComponentModel;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Exposes document operations to the Epic SPA and calling agent through the existing MCP connection.
/// </summary>
/// <remarks>
/// Operations demand their declared capability and return JSON in structured content together with the same
/// JSON as text. Authorization, argument, format, conflict and Index storage failures become error tool results
/// through <see cref="IndexToolEnvelope"/>; cancellation and programming errors propagate to the MCP SDK. Tool
/// visibility is declared by <see cref="IndexToolSurface"/>.
/// </remarks>
internal sealed partial class IndexTools(IndexCatalogs catalogs, IndexDocuments documents, IndexSummaries summaries, IndexDossiers dossiers, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Opens the Index app without fetching document content for the agent.
    /// </summary>
    /// <remarks>
    /// A client that did not advertise MCP Apps receives <c>opened: false</c> and a text result that
    /// says where the app is available, so the agent never reports a view nobody can see.
    /// </remarks>
    /// <param name="requestContext">Supplies the capabilities the calling client sent at initialize.</param>
    /// <returns>Whether the app was handed to a client that can display it.</returns>
    [McpServerTool(Name = "index_open", ReadOnly = true, Destructive = false, Title = "Open Epic Index")]
    [Description("Legacy launcher for Epic Index. Use epic_open with module=index to open Index in Epic. Use the data tools directly for reads, uploads, index creation and dossier changes.")]
    public CallToolResult Open(RequestContext<CallToolRequestParams> requestContext) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? Run(IndexActions.Read, () => new { opened = true })
            : Run(IndexActions.Read, () => new { opened = false },
                McpAppDisplay.Unavailable("Epic Index app", "./epic.ps1 index") + " The Index data tools still work in this client.");

    /// <summary>
    /// Names the catalog operation used when the Index route opens.
    /// </summary>
    internal const string CatalogName = "index_catalog";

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
    /// Reads one completed document in the selected workspace and index.
    /// </summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false)]
    [Description("Reads the Markdown content of a completed Epic Index document.")]
    public ValueTask<CallToolResult> Read(Guid workspaceId, string shortKey, string documentId, CancellationToken cancellationToken) =>
        ReadAsync(async () => new { markdown = await documents.ReadMarkdownAsync(workspaceId, shortKey, documentId, cancellationToken) });

    /// <summary>
    /// Lists registered workspaces and indexes for navigation.
    /// </summary>
    [McpServerTool(Name = CatalogName, ReadOnly = true, Destructive = false)]
    [Description("Lists Epic workspaces and their indexes. Use index_sources with a workspace ID and index key to list folders and documents.")]
    public ValueTask<CallToolResult> Catalog(CancellationToken cancellationToken) => ReadAsync(() => catalogs.CatalogAsync(cancellationToken));

    /// <summary>
    /// Lists folders and current document metadata in the selected index.
    /// </summary>
    [McpServerTool(Name = "index_sources", ReadOnly = true, Destructive = false)]
    [Description("Lists folders and current document metadata for one Epic Index.")]
    public ValueTask<CallToolResult> Sources(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        ReadAsync(() => catalogs.SourcesAsync(workspaceId, shortKey, cancellationToken));

    /// <summary>
    /// Starts an index in an existing workspace.
    /// </summary>
    [McpServerTool(Name = CreateName, ReadOnly = false, Destructive = false)]
    [Description("Creates a knowledge index in a registered Epic workspace.")]
    public CallToolResult Create(Guid workspaceId, string shortKey, string title, string? description,
        CancellationToken cancellationToken) =>
        Run(IndexActions.Write, () => catalogs.CreateIndex(workspaceId, shortKey, title, description ?? "", cancellationToken));

    /// <summary>
    /// Creates a flat upload destination within an index.
    /// </summary>
    [McpServerTool(Name = FolderName, ReadOnly = false, Destructive = false)]
    [Description("Creates a folder in an Epic knowledge index.")]
    public CallToolResult CreateFolder(Guid workspaceId, string shortKey, string name) =>
        Run(IndexActions.Write, () => catalogs.CreateFolder(workspaceId, shortKey, name));

    /// <summary>
    /// Acknowledges one UTF-8 Markdown upload without presenting old metadata as current.
    /// </summary>
    /// <remarks>
    /// Content is base64-encoded UTF-8, limited to 10 MiB of decoded bytes. The filename must be a
    /// Windows-safe <c>.md</c> leaf name. Null title uses the filename stem; null description becomes empty.
    /// The original bytes, including any BOM and line endings, are retained. The result contains a durable
    /// receipt and a creation flag; read the index's sources separately for current title and description.
    /// </remarks>
    [McpServerTool(Name = UploadName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Uploads one base64-encoded UTF-8 Markdown file to an Epic knowledge index folder. Reuse the upload ID for an identical retry. Returns a receipt and created flag; read index_sources for current metadata.")]
    public CallToolResult Upload(Guid uploadId, Guid workspaceId, string shortKey, Guid folderId, string fileName,
        string contentBase64, string? title, string? description, CancellationToken cancellationToken) =>
        RunUpload(() => documents.Upload(new(uploadId, new(workspaceId, shortKey), folderId, fileName, contentBase64, title, description), cancellationToken));

    /// <summary>
    /// Names the app operation that reserves a document summary.
    /// </summary>
    internal const string RequestSummaryName = "index_document_summary_request";

    /// <summary>
    /// Names the conversation operation that reads a reserved summary source.
    /// </summary>
    internal const string ReadSummaryName = "index_document_summary_read";

    /// <summary>
    /// Reads only the document bound to the request and requires Index read access.
    /// </summary>
    [McpServerTool(Name = ReadSummaryName, ReadOnly = true, Destructive = false)]
    [Description("Reads the stored Markdown selected for an Epic Index summary. Use the request ID from the Index conversation message.")]
    public ValueTask<CallToolResult> ReadSummary(Guid requestId, CancellationToken cancellationToken) =>
        ReadAsync(async () => new { markdown = await summaries.ReadSummaryAsync(requestId, cancellationToken) });

    /// <summary>
    /// Names the app operation that observes a saved summary.
    /// </summary>
    internal const string SummaryStatusName = "index_document_summary_status";

    /// <summary>
    /// Prepares a document reference for handoff to the conversation.
    /// </summary>
    [McpServerTool(Name = RequestSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Reserves an Index summary request for a stored Markdown document.")]
    public ValueTask<CallToolResult> RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle,
        CancellationToken cancellationToken) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, [IndexActions.Write, IndexActions.Read], async () =>
            ToolResults.Ok(await summaries.RequestSummaryAsync(workspaceId, shortKey, documentId, suggestTitle, cancellationToken)));

    /// <summary>
    /// Reports whether an agent completed the requested summary.
    /// </summary>
    [McpServerTool(Name = SummaryStatusName, ReadOnly = true, Destructive = false)]
    [Description("Checks whether a requested Index summary has been saved.")]
    public ValueTask<CallToolResult> SummaryStatus(Guid requestId, CancellationToken cancellationToken) =>
        ReadAsync(() => summaries.SummaryStatusAsync(requestId, cancellationToken));

    /// <summary>
    /// Names the operation that persists a generated description.
    /// </summary>
    internal const string SaveSummaryName = "index_document_summary_save";

    /// <summary>
    /// Saves the summary against a completed document in the selected index.
    /// </summary>
    /// <remarks>
    /// Supply one to three nonblank entries, totaling at most 700 UTF-16 characters after trimming and
    /// joining with spaces. Suggested titles are limited to 150 UTF-16 characters. A completed reservation
    /// returns its original saved metadata; a superseded reservation is rejected.
    /// </remarks>
    [McpServerTool(Name = SaveSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Completes a pending Epic Index request with one to three short summary sentences. Use the request ID from the Index conversation message. Supply a suggested title only when requested.")]
    public CallToolResult SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle = null) =>
        Run(IndexActions.Write, () => summaries.SaveSummary(requestId, sentences, suggestedTitle));

    private CallToolResult Run<T>(string action, Func<T> operation, string? summary = null) =>
        IndexToolEnvelope.Instance.Run(authorization, action, () => ToolResults.Ok(operation(), summary));

    private ValueTask<CallToolResult> ReadAsync<T>(Func<Task<T>> operation) =>
        IndexToolEnvelope.Instance.RunAsync(authorization, IndexActions.Read, async () => ToolResults.Ok(await operation()));

    private CallToolResult RunUpload<T>(Func<T> operation) =>
        IndexToolEnvelope.Instance.Run(authorization, IndexActions.Write, () => ToolResults.Ok(operation()), UploadFailure);

    private static CallToolResult UploadFailure(string message, Exception error)
    {
        // A preflight refusal cannot settle an earlier send. Only the upload store's replay check can.
        return error is UploadConflictException
            ? ToolResults.Error(message, WriteOutcome.NotCommitted)
            : WriteFailure(message, error);
    }

    private static CallToolResult WriteFailure(string message, Exception error) =>
        error is CapabilityDeniedException or OperationBudgetExceededException or ArgumentException or FormatException or IndexConflictException
            ? ToolResults.Rejected(message)
            : ToolResults.Error(message);
}
