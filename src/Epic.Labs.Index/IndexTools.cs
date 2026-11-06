using System.ComponentModel;
using System.Text.Json;
using System.Text;
using Epic.Mcp;
using Microsoft.Data.Sqlite;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Exposes document operations to the Epic SPA and calling agent through the existing MCP connection.
/// </summary>
[McpServerToolType]
internal sealed class IndexTools(IndexStore store, ICapabilityAuthorization authorization)
{
    private const string WorkspaceUri = "ui://epic/workspace/app.html";

    /// <summary>Names the catalog operation used when the Index route opens.</summary>
    internal const string CatalogName = "index_catalog";

    /// <summary>Names the workspace index creation operation.</summary>
    internal const string CreateName = "index_create";

    /// <summary>Names the folder creation operation.</summary>
    internal const string FolderName = "index_folder_create";

    /// <summary>Names the upload operation.</summary>
    internal const string UploadName = "index_upload";

    /// <summary>Names the agent operation that stores a dossier summary as a document.</summary>
    internal const string SaveWorkItemDossierName = WorkItemDossierContract.SaveToolName;

    /// <summary>Names the operation used to open a saved document.</summary>
    internal const string ReadName = "index_document_read";

    /// <summary>Reads one completed document in the selected workspace and index.</summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false)]
    [Description("Reads the Markdown content of a completed Epic Index document.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Read(Guid workspaceId, string shortKey, string documentId) =>
        Run("index.read", () => new { markdown = store.ReadMarkdown(workspaceId, shortKey, new Domain.DocumentId(documentId)) });

    /// <summary>Lists registered workspaces and their Index contents.</summary>
    [McpServerTool(Name = CatalogName, ReadOnly = true, Destructive = false)]
    [Description("Lists Epic workspaces and their knowledge indexes, folders, and uploaded Markdown.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public CallToolResult Catalog() => Run("index.read", () => store.Catalog());

    /// <summary>Saves the calling agent's summary as document content rather than description metadata.</summary>
    [McpServerTool(Name = SaveWorkItemDossierName, ReadOnly = false, Destructive = false, Title = "Save work item dossier to Epic Index")]
    [Description("Saves the calling agent's work item summary as a new Markdown document in an existing Epic Index folder. Use the exact dossierTemplate returned by open_work_item: # Dossier: <title>, ## Executive summary, ## Facts, # Requirements, ## People, ## Opinions, with the supplied table columns. Cite work item URLs in Sourced? and relevant People or Opinions cells. Use index_catalog to resolve workspaceId, shortKey and folderId. fileName must be a safe .md leaf name. Existing filenames are rejected. The document title comes from the dossier heading; description is optional list metadata. Returns the persisted document ID and metadata.")]
    public CallToolResult SaveWorkItemDossier(Guid workspaceId, string shortKey, Guid folderId, string fileName,
        [Description("Complete dossier Markdown with the required headings, tables, executive summary and source links.")] string markdown,
        CancellationToken cancellationToken, string? description = null) =>
        Run("index.write", () =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            ArgumentException.ThrowIfNullOrWhiteSpace(markdown);
            var text = markdown.ReplaceLineEndings("\r\n");
            var encoding = new UTF8Encoding(false, true);
            if (encoding.GetByteCount(text) > Domain.MarkdownDocument.MaximumSize)
                throw new ArgumentException("Markdown documents are limited to 10 MiB.", nameof(markdown));
            var title = WorkItemDossierMarkdown.ReadTitle(text);
            return store.Upload(workspaceId, shortKey, folderId, fileName, Convert.ToBase64String(encoding.GetBytes(text)),
                title, description, cancellationToken);
        });

    /// <summary>Starts an index in an existing workspace.</summary>
    [McpServerTool(Name = CreateName, ReadOnly = false, Destructive = false)]
    [Description("Creates a knowledge index in a registered Epic workspace.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Create(Guid workspaceId, string shortKey, string title, string? description,
        CancellationToken cancellationToken) =>
        Run("index.write", () => store.CreateIndex(workspaceId, shortKey, title, description ?? "", cancellationToken));

    /// <summary>Creates a flat upload destination within an index.</summary>
    [McpServerTool(Name = FolderName, ReadOnly = false, Destructive = false)]
    [Description("Creates a folder in an Epic knowledge index.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult CreateFolder(Guid workspaceId, string shortKey, string name) =>
        Run("index.write", () => store.CreateFolder(workspaceId, shortKey, name));

    /// <summary>Saves one UTF-8 Markdown file and returns its metadata.</summary>
    [McpServerTool(Name = UploadName, ReadOnly = false, Destructive = false)]
    [Description("Uploads one base64-encoded UTF-8 Markdown file to an Epic knowledge index folder.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult Upload(Guid workspaceId, string shortKey, Guid folderId, string fileName,
        string contentBase64, string? title, string? description, CancellationToken cancellationToken) =>
        Run("index.write", () => store.Upload(workspaceId, shortKey, folderId, fileName, contentBase64,
            title, description, cancellationToken));

    /// <summary>Names the app operation that reserves a document summary.</summary>
    internal const string RequestSummaryName = "index_document_summary_request";

    /// <summary>Names the conversation operation that reads a reserved summary source.</summary>
    internal const string ReadSummaryName = "index_document_summary_read";

    /// <summary>Reads only the document bound to the request and requires Index read access.</summary>
    [McpServerTool(Name = ReadSummaryName, ReadOnly = true, Destructive = false)]
    [Description("Reads the stored Markdown selected for an Epic Index summary. Use the request ID from the Index conversation message.")]
    public CallToolResult ReadSummary(Guid requestId) => Run("index.read", () => new { markdown = store.ReadSummary(requestId) });

    /// <summary>Names the app operation that observes a saved summary.</summary>
    internal const string SummaryStatusName = "index_document_summary_status";

    /// <summary>Prepares a document reference for handoff to the conversation.</summary>
    [McpServerTool(Name = RequestSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Reserves an Index summary request for a stored Markdown document.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle) =>
        Run("index.write", () =>
        {
            authorization.Demand("index.read");
            return store.RequestSummary(workspaceId, shortKey, new Domain.DocumentId(documentId), suggestTitle);
        });

    /// <summary>Reports whether an agent completed the requested summary.</summary>
    [McpServerTool(Name = SummaryStatusName, ReadOnly = true, Destructive = false)]
    [Description("Checks whether a requested Index summary has been saved.")]
    [McpAppUi(ResourceUri = WorkspaceUri, Visibility = [McpUiToolVisibility.App])]
    public CallToolResult SummaryStatus(Guid requestId) => Run("index.read", () => store.SummaryStatus(requestId));

    /// <summary>Names the operation that persists a generated description.</summary>
    internal const string SaveSummaryName = "index_document_summary_save";

    /// <summary>Saves the summary against a completed document in the selected index.</summary>
    [McpServerTool(Name = SaveSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Completes a pending Epic Index request with one to three short summary sentences. Use the request ID from the Index conversation message. Supply a suggested title only when requested.")]
    public CallToolResult SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle = null) =>
        Run("index.write", () => store.SaveSummary(requestId, sentences, suggestedTitle));

    private CallToolResult Run<T>(string action, Func<T> operation)
    {
        try
        {
            authorization.Demand(action);
            return new CallToolResult { StructuredContent = JsonSerializer.SerializeToElement(operation(), ModuleContract.Json) };
        }
        catch (UnauthorizedAccessException)
        {
            return Error("Index access is not authorized.");
        }
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException)
        {
            return Error(error.Message);
        }
        catch (SqliteException error) when (error.SqliteErrorCode == 19)
        {
            return Error("That index, folder, or filename already exists.");
        }
        catch (IOException)
        {
            return Error("Epic could not access the Index files. Check the workspace upload directory and retry.");
        }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
