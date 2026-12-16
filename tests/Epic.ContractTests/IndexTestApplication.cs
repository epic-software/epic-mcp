using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

internal sealed class IndexTestApplication(IndexTestStore store)
{
    internal IndexCatalogs Catalogs { get; } = new(store);
    internal IndexDocuments Documents { get; } = new(store);
    internal IndexSummaries Summaries { get; } = new(store, store);
    internal IndexDossiers Dossiers { get; } = new(store);

    /// <summary>
    /// Prepares the current schema and one empty Index for a case to populate.
    /// </summary>
    internal static async Task<IndexTestApplication> CreateAsync(string database, Guid workspace, string workspaceCode, string workspaceName,
        string shortKey, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(database, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), workspaceCode, workspaceName);
        }

        var app = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
        app.Catalogs.CreateIndex(workspace, shortKey, "Research", "", cancellationToken);
        return app;
    }

    /// <summary>
    /// Supplies the same Index services to the registered tool and the MCP session fixture.
    /// </summary>
    internal void RegisterServices(IServiceCollection services, ICapabilityAuthorization authorization) =>
        services.AddSingleton(Catalogs).AddSingleton(Documents).AddSingleton(Summaries).AddSingleton(Dossiers).AddSingleton(authorization);

    internal IndexToolCalls Tools(ICapabilityAuthorization authorization, CancellationToken cancellationToken) =>
        new(this, authorization, cancellationToken);

    internal sealed record IndexToolCalls(IndexTestApplication Application, ICapabilityAuthorization Authorization, CancellationToken CancellationToken)
    {
        internal Task<CallToolResult> CallAsync(string name, object arguments, CancellationToken? token = null) =>
            RegisteredTools.InvokeAsync(new IndexModule(), services => Application.RegisterServices(services, Authorization),
                name, arguments, token ?? CancellationToken);

        internal Task<CallToolResult> SourcesAsync(Guid workspaceId, string shortKey) => CallAsync("index_sources", new { workspaceId, shortKey });
        internal Task<CallToolResult> ReadAsync(Guid workspaceId, string shortKey, string documentId) =>
            CallAsync("index_document_read", new { workspaceId, shortKey, documentId });
        internal Task<CallToolResult> UploadAsync(Guid uploadId, Guid workspaceId, string shortKey, Guid folderId,
            string filename, string contentBase64, string? title, string? description, CancellationToken? token = null) =>
            CallAsync("index_upload", new { uploadId, workspaceId, shortKey, folderId, fileName = filename, contentBase64, title, description }, token);

        internal Task<CallToolResult> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId) =>
            CallAsync("index_dossier_source_read", new { workspaceId, shortKey, dossierId, revisionId, documentId });

        internal Task<CallToolResult> UploadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId, string fileName, string contentBase64) =>
            CallAsync("index_dossier_upload", new { workspaceId, shortKey, dossierId, uploadRevisionId, folderId = (Guid?)null, fileName, contentBase64, title = (string?)null });
    }
}
