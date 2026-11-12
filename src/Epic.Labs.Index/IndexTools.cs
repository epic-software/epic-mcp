using System.ComponentModel;
using System.Text.Json;
using Epic.Labs.Index.Contracts.Dossiers;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Index;

/// <summary>
/// Exposes document operations to the Epic SPA and calling agent through the existing MCP connection.
/// </summary>
internal sealed partial class IndexTools(IndexDocuments documents, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Opens the Index app without fetching document content for the agent.
    /// </summary>
    [McpServerTool(Name = "index_open", ReadOnly = true, Destructive = false, Title = "Open Epic Index")]
    [McpMeta("openai/ui", JsonValue = """{"entrypoints":[{"type":"thread"}]}""")]
    [Description("Opens the native Epic Index app. Call only when the user explicitly asks to open the app or browse its interface. Use the data tools directly for reads, uploads, index creation and dossier changes. When working in a project, pass the same stable project key each time so Index can open its linked workspace.")]
    public CallToolResult Open([Description("Stable project identifier, such as a shared key or a repository root.")] string? projectKey = null) =>
        Run(WorkItemDossierHandoff.CatalogAction, () => new { opened = true, projectKey = IndexDocuments.ResolveProjectKey(projectKey) });

    /// <summary>Names the catalog operation used when the Index route opens.</summary>
    internal const string CatalogName = WorkItemDossierHandoff.CatalogToolName;

    /// <summary>Names the workspace index creation operation.</summary>
    internal const string CreateName = "index_create";

    /// <summary>Names the folder creation operation.</summary>
    internal const string FolderName = "index_folder_create";

    /// <summary>Names the upload operation.</summary>
    internal const string UploadName = "index_upload";

    /// <summary>Names the agent operation that stores a dossier summary as a document.</summary>
    internal const string SaveWorkItemDossierName = WorkItemDossierHandoff.SaveToolName;

    /// <summary>Names the operation used to open a saved document.</summary>
    internal const string ReadName = "index_document_read";

    /// <summary>Reads one completed document in the selected workspace and index.</summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false)]
    [Description("Reads the Markdown content of a completed Epic Index document.")]
    public CallToolResult Read(Guid workspaceId, string shortKey, string documentId) =>
        Run("index.read", () => new { markdown = documents.ReadMarkdown(workspaceId, shortKey, documentId) });

    /// <summary>Lists registered workspaces and their Index contents.</summary>
    [McpServerTool(Name = CatalogName, ReadOnly = true, Destructive = false)]
    [Description("Lists Epic workspaces, their Index contents, and the linked workspace when a project key is available.")]
    public CallToolResult Catalog(string? projectKey = null) => Run(WorkItemDossierHandoff.CatalogAction, () => documents.Catalog(projectKey));

    /// <summary>
    /// Remembers the workspace selected by the user for this project.
    /// </summary>
    [McpServerTool(Name = "index_project_workspace_link", ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Links a stable project key to the selected Epic workspace.")]
    public CallToolResult LinkProjectWorkspace(string projectKey, Guid workspaceId) => Run("index.write", () =>
    {
        documents.LinkProjectWorkspace(projectKey, workspaceId);
        return new { workspaceId };
    });

    /// <summary>Saves the calling agent's summary as document content rather than description metadata.</summary>
    [McpServerTool(Name = SaveWorkItemDossierName, ReadOnly = false, Destructive = false, Title = "Save work item dossier to Epic Index")]
    [Description("Saves a Markdown work item dossier in an existing Epic Index folder. Use " + CatalogName + " to resolve workspaceId, shortKey and folderId. " +
        "fileName must be a safe .md leaf name. Existing filenames are rejected. The document title comes from the dossier heading. " +
        "The description is optional list metadata. Returns the persisted document ID and metadata.")]
    public CallToolResult SaveWorkItemDossier(Guid workspaceId, string shortKey, Guid folderId, string fileName,
        [Description("Complete dossier Markdown with the required headings, tables, executive summary and source links.")] string markdown,
        CancellationToken cancellationToken, string? description = null) =>
        Run(WorkItemDossierHandoff.SaveAction,
            () => documents.SaveDossier(workspaceId, shortKey, folderId, fileName, markdown, description, cancellationToken));

    /// <summary>Starts an index in an existing workspace.</summary>
    [McpServerTool(Name = CreateName, ReadOnly = false, Destructive = false)]
    [Description("Creates a knowledge index in a registered Epic workspace.")]
    public CallToolResult Create(Guid workspaceId, string shortKey, string title, string? description,
        CancellationToken cancellationToken) =>
        Run("index.write", () => documents.CreateIndex(workspaceId, shortKey, title, description ?? "", cancellationToken));

    /// <summary>Creates a flat upload destination within an index.</summary>
    [McpServerTool(Name = FolderName, ReadOnly = false, Destructive = false)]
    [Description("Creates a folder in an Epic knowledge index.")]
    public CallToolResult CreateFolder(Guid workspaceId, string shortKey, string name) =>
        Run("index.write", () => documents.CreateFolder(workspaceId, shortKey, name));

    /// <summary>Saves one UTF-8 Markdown file and returns its metadata.</summary>
    [McpServerTool(Name = UploadName, ReadOnly = false, Destructive = false)]
    [Description("Uploads one base64-encoded UTF-8 Markdown file to an Epic knowledge index folder.")]
    public CallToolResult Upload(Guid workspaceId, string shortKey, Guid folderId, string fileName,
        string contentBase64, string? title, string? description, CancellationToken cancellationToken) =>
        Run("index.write", () => documents.Upload(workspaceId, shortKey, folderId, fileName, contentBase64,
            title, description, cancellationToken));

    /// <summary>Names the app operation that reserves a document summary.</summary>
    internal const string RequestSummaryName = "index_document_summary_request";

    /// <summary>Names the conversation operation that reads a reserved summary source.</summary>
    internal const string ReadSummaryName = "index_document_summary_read";

    /// <summary>Reads only the document bound to the request and requires Index read access.</summary>
    [McpServerTool(Name = ReadSummaryName, ReadOnly = true, Destructive = false)]
    [Description("Reads the stored Markdown selected for an Epic Index summary. Use the request ID from the Index conversation message.")]
    public CallToolResult ReadSummary(Guid requestId) => Run("index.read", () => new { markdown = documents.ReadSummary(requestId) });

    /// <summary>Names the app operation that observes a saved summary.</summary>
    internal const string SummaryStatusName = "index_document_summary_status";

    /// <summary>Prepares a document reference for handoff to the conversation.</summary>
    [McpServerTool(Name = RequestSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Reserves an Index summary request for a stored Markdown document.")]
    public CallToolResult RequestSummary(Guid workspaceId, string shortKey, string documentId, bool suggestTitle) =>
        Run("index.write", () =>
        {
            authorization.Demand("index.read");
            return documents.RequestSummary(workspaceId, shortKey, documentId, suggestTitle);
        });

    /// <summary>Reports whether an agent completed the requested summary.</summary>
    [McpServerTool(Name = SummaryStatusName, ReadOnly = true, Destructive = false)]
    [Description("Checks whether a requested Index summary has been saved.")]
    public CallToolResult SummaryStatus(Guid requestId) => Run("index.read", () => documents.SummaryStatus(requestId));

    /// <summary>Names the operation that persists a generated description.</summary>
    internal const string SaveSummaryName = "index_document_summary_save";

    /// <summary>Saves the summary against a completed document in the selected index.</summary>
    [McpServerTool(Name = SaveSummaryName, ReadOnly = false, Destructive = false)]
    [Description("Completes a pending Epic Index request with one to three short summary sentences. Use the request ID from the Index conversation message. Supply a suggested title only when requested.")]
    public CallToolResult SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle = null) =>
        Run("index.write", () => documents.SaveSummary(requestId, sentences, suggestedTitle));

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
        catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or IndexStorageException)
        {
            return Error(error.Message);
        }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
