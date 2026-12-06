using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the registered SQL ports without naming private adapter or row types.
/// </summary>
internal sealed class IndexTestStore(string path, IWorkspaceCatalogQueryService catalog) : IIndexCatalogStore, IIndexDocumentStore, IIndexSummaryStore, IDossierStore
{
    private T Use<TPort, T>(Func<TPort, T> operation) where TPort : notnull
    {
        var services = new ServiceCollection();
        services.AddSingleton(catalog);
        services.AddIndexDataSql(path);
        using ServiceProvider provider = services.BuildServiceProvider();
        return operation(provider.GetRequiredService<TPort>());
    }

    private void Use<TPort>(Action<TPort> operation) where TPort : notnull =>
        Use<TPort, bool>(store => { operation(store); return true; });

    /// <inheritdoc/>
    public IndexCatalog Catalog() =>
        Use<IIndexCatalogStore, IndexCatalog>(store => store.Catalog());

    /// <inheritdoc/>
    public IndexSources Sources(Guid workspaceId, string shortKey) =>
        Use<IIndexCatalogStore, IndexSources>(store => store.Sources(workspaceId, shortKey));

    /// <inheritdoc/>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) =>
        Use<IIndexCatalogStore>(store => store.CreateIndex(index, cancellationToken));

    /// <inheritdoc/>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) =>
        Use<IIndexCatalogStore, Folder>(store => store.CreateFolder(workspaceId, shortKey, name));

    /// <inheritdoc/>
    public UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken) =>
        Use<IIndexDocumentStore, UploadStoreResult>(store => store.Upload(upload, cancellationToken));

    /// <inheritdoc/>
    public byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id) =>
        Use<IIndexDocumentStore, byte[]>(store => store.ReadDocument(workspaceId, shortKey, id));

    /// <inheritdoc/>
    public byte[] ReadSummarySource(Guid requestId) =>
        Use<IIndexSummaryStore, byte[]>(store => store.ReadSummarySource(requestId));

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) =>
        Use<IIndexSummaryStore>(store => store.ReserveSummary(workspaceId, shortKey, id, reservation));

    /// <inheritdoc/>
    public IndexSummaryStatus SummaryStatus(Guid requestId) =>
        Use<IIndexSummaryStore, IndexSummaryStatus>(store => store.SummaryStatus(requestId));

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate update) =>
        Use<IIndexSummaryStore, IndexDocumentSummary>(store => store.CompleteSummary(requestId, update));

    /// <inheritdoc/>
    public IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey) =>
        Use<IDossierStore, IReadOnlyList<DossierEntry>>(store => store.ListDossiers(workspaceId, shortKey));

    /// <inheritdoc/>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierRevision revision, string requestHash, CancellationToken cancellationToken) =>
        Use<IDossierStore, DossierEntry>(store => store.SaveDossier(workspaceId, shortKey, revision, requestHash, cancellationToken));

    /// <inheritdoc/>
    public DossierOutline ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId) =>
        Use<IDossierStore, DossierOutline>(store => store.ReadDossier(workspaceId, shortKey, dossierId, revisionId));

    /// <inheritdoc/>
    public DossierActivitySnapshot[] ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId, int? beforeSequence, int limit) =>
        Use<IDossierStore, DossierActivitySnapshot[]>(store => store.ReadDossierActivity(workspaceId, shortKey, dossierId, beforeSequence, limit));

    /// <inheritdoc/>
    public (DossierPageSnapshot Page, DossierStatementDraft[] Statements) ReadDossierPage(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, Guid pageId) =>
        Use<IDossierStore, (DossierPageSnapshot Page, DossierStatementDraft[] Statements)>(store => store.ReadDossierPage(workspaceId, shortKey, dossierId, revisionId, pageId));

    /// <inheritdoc/>
    public byte[] ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId) =>
        Use<IDossierStore, byte[]>(store => store.ReadDossierSource(workspaceId, shortKey, dossierId, revisionId, documentId));

    /// <inheritdoc/>
    public DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId, Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken) =>
        Use<IDossierStore, DossierEntry>(store => store.UploadDossierSource(workspaceId, shortKey, dossierId, uploadRevisionId, folderId, document, bytes, executiveSummary, cancellationToken));

    /// <inheritdoc/>
    public DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId) =>
        Use<IDossierStore, DossierDraft>(store => store.EditDossier(workspaceId, shortKey, dossierId));
}
