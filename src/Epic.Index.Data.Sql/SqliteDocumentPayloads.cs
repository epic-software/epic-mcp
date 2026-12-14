using Epic.Index;
using Epic.Index.Data.EntityFramework.Payloads;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Reads the bytes of documents from the table that keeps them beside the document rows.
/// </summary>
/// <remarks>
/// The bytes of a new document commit with its row, through the document repository of the write. Nothing is
/// therefore kept before a write begins, and no bytes are ever kept without their document.
/// </remarks>
/// <param name="factory">Creates a context for each operation.</param>
/// <param name="catalog">Resolves the workspace of a reference, so no bytes are read outside the workspaces this installation serves.</param>
internal sealed class SqliteDocumentPayloads(IDbContextFactory<IndexDbContext> factory, IWorkspaceCatalogQueryService catalog) : IDocumentPayloads
{
    private readonly SqliteUnitOfWork<IndexDbContext> _work = new(factory, QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    public Task KeepAsync(PayloadReference reference, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

    /// <inheritdoc/>
    public Task<byte[]?> FindAsync(PayloadReference reference, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reference);
        return _work.ReadAsync(
            db => DocumentPayloadTable.FindAsync(db, catalog.RequireWorkspace(reference.WorkspaceId, cancellationToken), reference.ShortKey,
                reference.DocumentId, cancellationToken),
            IndexStorageFailures.Translate, cancellationToken);
    }
}
