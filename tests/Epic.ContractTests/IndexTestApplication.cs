using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

internal sealed class IndexTestApplication(IndexTestStore store)
{
    internal IndexCatalogs Catalogs { get; } = new(store, store);
    internal IndexDocuments Documents { get; } = new(store, store);
    internal IndexSummaries Summaries => new(store, Documents);
    internal IndexDossiers Dossiers { get; } = new(store, store);
    internal IndexChanges Changes { get; } = new(store);
    internal IIndexPublishReceipts Receipts => store;

    internal IndexToolCalls Tools(ICapabilityAuthorization authorization) => new(this, authorization);

    internal sealed record IndexToolCalls(IndexTestApplication Application, ICapabilityAuthorization Authorization)
    {
        internal CallToolResult Call(string name, object arguments, CancellationToken token = default) =>
            RegisteredTools.InvokeAsync(LocalIndexModule.Create(NoDatabase.Path), services =>
            {
                services.AddSingleton<IIndexCatalogs>(Application.Catalogs);
                services.AddSingleton<IIndexAccess>(Application.Catalogs);
                services.AddSingleton<IIndexDocuments>(Application.Documents);
                services.AddSingleton(Application.Summaries);
                services.AddSingleton<IIndexDossiers>(Application.Dossiers);
                services.AddSingleton(Application.Changes);
                services.AddSingleton(Authorization);
            }, name, arguments, token).GetAwaiter().GetResult();

        internal CallToolResult Sources(Guid workspaceId, string shortKey) => Call("index_sources", new { workspaceId, shortKey });
        internal CallToolResult Read(Guid workspaceId, string shortKey, string documentId) =>
            Call("index_document_read", new { workspaceId, shortKey, documentId });
        internal CallToolResult Upload(Guid uploadId, Guid workspaceId, string shortKey, Guid folderId,
            string filename, string contentBase64, string? title, string? description, CancellationToken token) =>
            Call("index_upload", new { uploadId, workspaceId, shortKey, folderId, fileName = filename, contentBase64, title, description }, token);

        internal CallToolResult ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, string documentId) =>
            Call("index_dossier_source_read", new { workspaceId, shortKey, dossierId, revisionId, documentId });

        internal CallToolResult UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId, string fileName, string contentBase64) =>
            Call("index_dossier_upload", new { workspaceId, shortKey, dossierId, uploadRevisionId, folderId = (Guid?)null, fileName, contentBase64, title = (string?)null });
    }
}
