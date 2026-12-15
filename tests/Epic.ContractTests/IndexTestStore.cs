using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the registered SQL ports without naming private adapter or row types.
/// </summary>
internal sealed class IndexTestStore(string path, IWorkspaceCatalogQueryService catalog, LostSqliteCommitAcknowledgement? acknowledgement = null) : IIndexUnitOfWork, IIndexCatalogReader, IDocumentPayloads, IIndexSummaryStore, IIndexChangeStore, IIndexPublishReceipts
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

    private async Task<T> UseAsync<TPort, T>(Func<TPort, Task<T>> operation, bool write = false) where TPort : notnull
    {
        var services = new ServiceCollection();
        services.AddSingleton(catalog);
        services.AddIndexDataSql(path);
        if (write)
        {
            acknowledgement?.AttachTo(services);
        }

        await using ServiceProvider provider = services.BuildServiceProvider();
        return await operation(provider.GetRequiredService<TPort>());
    }

    /// <inheritdoc/>
    public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken) =>
        UseAsync<IIndexUnitOfWork, T>(work => work.ReadAsync(scope, read, cancellationToken));

    /// <inheritdoc/>
    public Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
        CancellationToken cancellationToken) =>
        UseAsync<IIndexUnitOfWork, T>(work => work.WriteAsync(scope, unconfirmed, write, cancellationToken), write: true);

    /// <inheritdoc/>
    public Task<IndexCatalog> CatalogAsync(CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogReader, IndexCatalog>(reader => reader.CatalogAsync(cancellationToken));

    /// <inheritdoc/>
    public Task<IReadOnlyList<IndexEntry>> IndexesAsync(CatalogIndexKey? after, int count, CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogReader, IReadOnlyList<IndexEntry>>(reader => reader.IndexesAsync(after, count, cancellationToken));

    /// <inheritdoc/>
    public Task<IReadOnlyList<IndexWorkspace>> WorkspacesAsync(Guid? after, int count, CancellationToken cancellationToken) =>
        UseAsync<IIndexCatalogReader, IReadOnlyList<IndexWorkspace>>(reader => reader.WorkspacesAsync(after, count, cancellationToken));

    /// <inheritdoc/>
    public Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) =>
        UseAsync<IDocumentPayloads, bool>(async payloads =>
        {
            await payloads.KeepAsync(reference, bytes, cancellationToken);
            return true;
        });

    /// <inheritdoc/>
    public Task<byte[]?> FindAsync(PayloadReference reference, CancellationToken cancellationToken) =>
        UseAsync<IDocumentPayloads, byte[]?>(payloads => payloads.FindAsync(reference, cancellationToken));

    /// <inheritdoc/>
    public IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken) =>
        Use<IIndexChangeStore, IndexChange>(store => store.CreateIndex(index, request, cancellationToken));

    /// <inheritdoc/>
    public IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken) =>
        Use<IIndexChangeStore, IndexChange>(store => store.AddDocument(document, request, cancellationToken));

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
