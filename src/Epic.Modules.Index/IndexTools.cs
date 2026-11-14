using System.ComponentModel;
using System.Text.Json;
using Epic.Index;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Index;

/// <summary>
/// Exposes document operations to the Epic SPA and calling agent through the existing MCP connection.
/// </summary>
/// <remarks>
/// Operations demand their declared capability and return JSON in structured content. Authorization,
/// argument, format, operation and Index storage failures become error tool results. Cancellation
/// propagates to the MCP caller. Tool visibility is declared by <see cref="IndexToolSurface"/>.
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
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    [Description("Opens the native Epic Index app. Call only when the user explicitly asks to open the app or browse its interface. Use the data tools directly for reads, uploads, index creation and dossier changes.")]
    public CallToolResult Open(RequestContext<CallToolRequestParams> requestContext) =>
        McpAppDisplay.IsAvailable(requestContext.Server.ClientCapabilities)
            ? Run("index.read", () => new { opened = true })
            : Run("index.read", () => new { opened = false },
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
    public CallToolResult Read(Guid workspaceId, string shortKey, string documentId) =>
        Run("index.read", () => new { markdown = documents.ReadMarkdown(workspaceId, shortKey, documentId) });

    /// <summary>
    /// Lists registered workspaces and their Index contents.
    /// </summary>
    [McpServerTool(Name = CatalogName, ReadOnly = true, Destructive = false)]
    [Description("Lists Epic workspaces and their Index contents. Select a workspace and index explicitly for subsequent operations.")]
    public CallToolResult Catalog() => Run("index.read", () => catalogs.Catalog());

    /// <summary>
    /// Starts an index in an existing workspace.
    /// </summary>
    [McpServerTool(Name = CreateName, ReadOnly = false, Destructive = false)]
    [Description("Creates a knowledge index in a registered Epic workspace.")]
    public CallToolResult Create(Guid workspaceId, string shortKey, string title, string? description,
        CancellationToken cancellationToken) =>
        Run("index.write", () => catalogs.CreateIndex(workspaceId, shortKey, title, description ?? "", cancellationToken));

    /// <summary>
    /// Creates a flat upload destination within an index.
    /// </summary>
    [McpServerTool(Name = FolderName, ReadOnly = false, Destructive = false)]
    [Description("Creates a folder in an Epic knowledge index.")]
    public CallToolResult CreateFolder(Guid workspaceId, string shortKey, string name) =>
        Run("index.write", () => catalogs.CreateFolder(workspaceId, shortKey, name));

    /// <summary>
    /// Acknowledges one UTF-8 Markdown upload without presenting old metadata as current.
    /// </summary>
    /// <remarks>
    /// Content is base64-encoded UTF-8, limited to 10 MiB of decoded bytes. The filename must be a
    /// Windows-safe <c>.md</c> leaf name. Null title uses the filename stem; null description becomes empty.
    /// The original bytes, including any BOM and line endings, are retained. The result contains a durable
    /// receipt and a creation flag; read the catalog separately for current title and description.
    /// </remarks>
    [McpServerTool(Name = UploadName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Uploads one base64-encoded UTF-8 Markdown file to an Epic knowledge index folder. Reuse the upload ID for an identical retry. Returns a receipt and created flag; read index_catalog for current metadata.")]
    public CallToolResult Upload(Guid uploadId, Guid workspaceId, string shortKey, Guid folderId, string fileName,
        string contentBase64, string? title, string? description, CancellationToken cancellationToken) =>
        Run("index.write", () => documents.Upload(new(uploadId, new(workspaceId, shortKey), folderId, fileName, contentBase64, title, description), cancellationToken));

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
    public CallToolResult ReadSummary(Guid requestId) => Run("index.read", () => new { markdown = summaries.ReadSummary(requestId) });

    /// <summary>
    /// Names the app operation that observes a saved summary.
    /// </summary>
    internal const string SummaryStatusName = "index_document_summary_status";

    /// <summary>
    /// Prepares a document reference for handoff to the conversation.
    /// </summary>
    [McpServerTool(Name = RequestSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Reserves an Index summary request for a stored Markdown document.")]
    public CallToolResult RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle) =>
        Run("index.write", () =>
        {
            authorization.Demand("index.read");
            return summaries.RequestSummary(workspaceId, shortKey, documentId, suggestTitle);
        });

    /// <summary>
    /// Reports whether an agent completed the requested summary.
    /// </summary>
    [McpServerTool(Name = SummaryStatusName, ReadOnly = true, Destructive = false)]
    [Description("Checks whether a requested Index summary has been saved.")]
    public CallToolResult SummaryStatus(Guid requestId) => Run("index.read", () => summaries.SummaryStatus(requestId));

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
        Run("index.write", () => summaries.SaveSummary(requestId, sentences, suggestedTitle));

    private CallToolResult Run<T>(string action, Func<T> operation, string? summary = null)
    {
        try
        {
            authorization.Demand(action);
            JsonElement content = JsonSerializer.SerializeToElement(operation(), ModuleContract.Json);
            return summary is null
                ? new CallToolResult { StructuredContent = content }
                : new CallToolResult { StructuredContent = content, Content = [new TextContentBlock { Text = summary }] };
        }
        catch (UnauthorizedAccessException)
        {
            return Error("Index access is not authorized.");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or IndexStorageException)
        {
            return Error(error.Message);
        }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
