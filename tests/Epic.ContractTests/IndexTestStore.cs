using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the registered SQL ports without naming private adapter or row types.
/// </summary>
internal sealed class IndexTestStore(string path, IWorkspaceCatalogQueryService catalog, LostSqliteCommitAcknowledgement? acknowledgement = null) : IIndexCatalogStore, IIndexDocumentStore, IIndexSummaryStore, IDossierStore, IIndexChangeStore, IIndexPublishReceipts
{
    private T Use<TPort, T>(Func<TPort, T> operation) where TPort : notnull
    {
        var services = new ServiceCollection();
        services.AddSingleton(catalog);
        services.AddIndexDataSql(path);
        acknowledgement?.AttachTo(services);
        using ServiceProvider provider = services.BuildServiceProvider();
        return operation(provider.GetRequiredService<TPort>());
    }

    private void Use<TPort>(Action<TPort> operation) where TPort : notnull =>
        Use<TPort, bool>(store => { operation(store); return true; });

    private async Task<T> UseAsync<TPort, T>(Func<TPort, Task<T>> operation) where TPort : notnull
    {
        var services = new ServiceCollection();
        services.AddSingleton(catalog);
        services.AddIndexDataSql(path);
        await using ServiceProvider provider = services.BuildServiceProvider();
        return await operation(provider.GetRequiredService<TPort>());
    }

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogStore, IndexCatalog>(store => store.CatalogAsync(cancellationToken));

    /// <inheritdoc/>
    public Task RequireIndexAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogStore, bool>(async store =>
        {
            await store.RequireIndexAsync(workspaceId, shortKey, cancellationToken);
            return true;
        });

    /// <inheritdoc/>
    public Task<IndexSources> SourcesAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogStore, IndexSources>(store => store.SourcesAsync(workspaceId, shortKey, cancellationToken));

    /// <inheritdoc/>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) =>
        Use<IIndexCatalogStore>(store => store.CreateIndex(index, cancellationToken));

    /// <inheritdoc/>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name, CancellationToken cancellationToken) =>
        Use<IIndexCatalogStore, Folder>(store => store.CreateFolder(workspaceId, shortKey, name, cancellationToken));

    /// <inheritdoc/>
    public UploadStoreResult<UploadResult> Upload(AdmittedUpload upload, CancellationToken cancellationToken) =>
        Use<IIndexDocumentStore, UploadStoreResult<UploadResult>>(store => store.Upload(upload, cancellationToken));

    /// <inheritdoc/>
    public AdmitDocumentResult AdmitDocument(AdmittedCopy admitted, CancellationToken cancellationToken) =>
        Use<IIndexDocumentStore, AdmitDocumentResult>(store => store.AdmitDocument(admitted, cancellationToken));

    /// <inheritdoc/>
    public IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken) =>
        Use<IIndexChangeStore, IndexChange>(store => store.CreateIndex(index, request, cancellationToken));

    /// <inheritdoc/>
    public IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken) =>
        Use<IIndexChangeStore, IndexChange>(store => store.AddDocument(document, request, cancellationToken));

    /// <inheritdoc/>
    public Task<byte[]> ReadDocumentAsync(Guid workspaceId, string shortKey, DocumentId id, CancellationToken cancellationToken) =>
        UseAsync<IIndexDocumentStore, byte[]>(store => store.ReadDocumentAsync(workspaceId, shortKey, id, cancellationToken));

    /// <inheritdoc/>
    public Task<byte[]> ReadSummarySourceAsync(Guid requestId, CancellationToken cancellationToken) =>
        UseAsync<IIndexSummaryStore, byte[]>(store => store.ReadSummarySourceAsync(requestId, cancellationToken));

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        Use<IIndexSummaryStore>(store => store.ReserveSummary(workspaceId, shortKey, id, reservation));

    /// <inheritdoc/>
    public Task<IndexSummaryStatus> SummaryStatusAsync(Guid requestId, CancellationToken cancellationToken) =>
        UseAsync<IIndexSummaryStore, IndexSummaryStatus>(store => store.SummaryStatusAsync(requestId, cancellationToken));

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) =>
        Use<IIndexSummaryStore, IndexDocumentSummary>(store => store.CompleteSummary(requestId, update));

    /// <inheritdoc/>
    public Task<IReadOnlyList<DossierEntry>> ListDossiersAsync(Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, IReadOnlyList<DossierEntry>>(store => store.ListDossiersAsync(workspaceId, shortKey, cancellationToken));

    /// <inheritdoc/>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash, CancellationToken cancellationToken) =>
        Use<IDossierStore, DossierEntry>(store => store.SaveDossier(workspaceId, shortKey, revision, requestHash, cancellationToken));

    /// <inheritdoc/>
    public Task<DossierOutline> ReadDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, DossierOutline>(store => store.ReadDossierAsync(workspaceId, shortKey, dossierId, revisionId, cancellationToken));

    /// <inheritdoc/>
    public Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence, int limit, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, DossierActivitySnapshot[]>(store => store.ReadDossierActivityAsync(workspaceId, shortKey, dossierId, beforeSequence, limit, cancellationToken));

    /// <inheritdoc/>
    public Task<(DossierPageSnapshot Page, DossierStatementDraft[] Statements)> ReadDossierPageAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, (DossierPageSnapshot Page, DossierStatementDraft[] Statements)>(store => store.ReadDossierPageAsync(workspaceId, shortKey, dossierId, revisionId, pageId, cancellationToken));

    /// <inheritdoc/>
    public Task<byte[]> ReadDossierSourceAsync(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, byte[]>(store => store.ReadDossierSourceAsync(workspaceId, shortKey, dossierId, revisionId, documentId, cancellationToken));

    /// <inheritdoc/>
    public UploadStoreResult<DossierEntry> UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId, Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken) =>
        Use<IDossierStore, UploadStoreResult<DossierEntry>>(store => store.UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, document, bytes, executiveSummary, cancellationToken));

    /// <inheritdoc/>
    public Task<DossierDraft> EditDossierAsync(Guid workspaceId, string shortKey, Guid dossierId, CancellationToken cancellationToken) =>
        UseAsync<IDossierStore, DossierDraft>(store => store.EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken));

    /// <inheritdoc/>
    public Task<IndexPublishReceipt?> FindAsync(string plan, CancellationToken cancellationToken) =>
        UseAsync<IIndexPublishReceipts, IndexPublishReceipt?>(receipts => receipts.FindAsync(plan, cancellationToken));

    /// <inheritdoc/>
    public Task<string> KeepAsync(string plan, string receipt, CancellationToken cancellationToken) =>
        UseAsync<IIndexPublishReceipts, string>(receipts => receipts.KeepAsync(plan, receipt, cancellationToken));

    /// <inheritdoc/>
    public Task ForgetAsync(string plan, string revision, CancellationToken cancellationToken) =>
        UseAsync<IIndexPublishReceipts, bool>(async receipts =>
        {
            await receipts.ForgetAsync(plan, revision, cancellationToken);
            return true;
        });
}
