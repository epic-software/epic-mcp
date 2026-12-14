using Epic.Index;
using Epic.Index.Domain;

namespace Epic.ContractTests;

/// <summary>
/// Runs the Index use cases, and reads retained dossiers, on the registered SQL ports of a test store.
/// </summary>
internal static class IndexTestStoreOperations
{
    internal static Task<IndexEntry> CreateIndexAsync(this IndexTestStore store, KnowledgeIndex index, CancellationToken cancellationToken) =>
        new IndexCatalogs(store, store).CreateIndexAsync(index.WorkspaceId, index.ShortKey, index.Title, index.Description, cancellationToken);

    internal static Task<IndexFolder> CreateFolderAsync(this IndexTestStore store, Guid workspaceId, string shortKey, string name,
        CancellationToken cancellationToken) =>
        new IndexCatalogs(store, store).CreateFolderAsync(workspaceId, shortKey, name, cancellationToken);

    internal static Task<IndexSources> SourcesAsync(this IndexTestStore store, Guid workspaceId, string shortKey,
        CancellationToken cancellationToken) =>
        new IndexCatalogs(store, store).SourcesAsync(workspaceId, shortKey, cancellationToken);

    internal static Task RequireIndexAsync(this IndexTestStore store, Guid workspaceId, string shortKey, CancellationToken cancellationToken) =>
        new IndexCatalogs(store, store).RequireIndexAsync(workspaceId, shortKey, cancellationToken);

    internal static Task<byte[]> ReadDocumentAsync(this IndexTestStore store, Guid workspaceId, string shortKey, DocumentId id,
        CancellationToken cancellationToken) =>
        new IndexDocuments(store, store).ReadDocumentAsync(workspaceId, shortKey, id, cancellationToken);

    internal static Task<DossierDraft> EditDossierAsync(this IndexTestStore store, Guid workspaceId, string shortKey, Guid dossierId,
        CancellationToken cancellationToken) =>
        new IndexDossiers(store, store).EditDossierAsync(workspaceId, shortKey, dossierId, cancellationToken);

    /// <summary>
    /// Reads one saved composition as the storage retains it: the main page unexpanded, with the statements it pins.
    /// </summary>
    /// <remarks>For the stored shape only, which no use case returns. A rule or a count of queries is asserted through <see cref="IndexDossiers.ReadDossierAsync"/>.</remarks>
    internal static Task<DossierOutline> ReadDossierAsync(this IndexTestStore store, Guid workspaceId, string shortKey, Guid dossierId,
        Guid? revisionId, CancellationToken cancellationToken) =>
        store.ReadAsync(new(workspaceId), async session =>
        {
            ISavedDossier saved = await session.Dossiers.FindAsync(shortKey, dossierId, revisionId, cancellationToken)
                ?? throw new IndexNotFoundException(DossierSaveRules.UnavailableRevision);
            DossierPageSnapshot main = await saved.MainPageAsync(cancellationToken);
            return new DossierOutline(saved.Entry, saved.ExecutiveSummary, main, await saved.LinksAsync(cancellationToken),
                await saved.SourcesAsync(cancellationToken), await saved.StatementsAsync([main], cancellationToken));
        }, cancellationToken);

    /// <summary>
    /// Reads the revisions of the activity view as the storage retains them, newest first.
    /// </summary>
    /// <remarks>For the stored shape only, which no use case returns. A rule or a count of queries is asserted through <see cref="IndexDossiers.ReadDossierActivityAsync"/>.</remarks>
    internal static Task<DossierActivitySnapshot[]> ReadDossierActivityAsync(this IndexTestStore store, Guid workspaceId, string shortKey,
        Guid dossierId, int? beforeSequence, int limit, CancellationToken cancellationToken) =>
        store.ReadAsync(new(workspaceId), async session =>
        {
            ISavedDossier head = await session.Dossiers.FindAsync(shortKey, dossierId, null, cancellationToken)
                ?? throw new IndexNotFoundException(DossierSaveRules.UnavailableRevision);
            return await head.HistoryAsync(beforeSequence, limit, cancellationToken);
        }, cancellationToken);
}
