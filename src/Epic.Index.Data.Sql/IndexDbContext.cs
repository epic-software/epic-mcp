using Epic.Index.Data.EntityFramework;
using Epic.Index.Data.EntityFramework.Payloads;
using Epic.Index.Data.Sql.Rows;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Keeps this module's tracking and mapping independent of other modules' models.
/// </summary>
/// <remarks>
/// The tables of the indexes, their documents and their dossiers come from <see cref="IndexDataContext"/>. This context
/// adds the receipts of publishes, which only an installation on a PC keeps, and stages the bytes of a document with its row. Every table is named by its configuration, so the name of a root does not name a table.
/// </remarks>
internal sealed class IndexDbContext(DbContextOptions<IndexDbContext> options) : IndexDataContext(options)
{
    /// <summary>
    /// The receipts of completed publishes, by plan.
    /// </summary>
    internal DbSet<IndexPublishReceiptRow> IndexPublishReceipts => Set<IndexPublishReceiptRow>();

    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc/>
    /// <remarks>Rows are immutable records that operations add or update in the database, so no query tracks what it reads.</remarks>
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        IndexDataModel.Configure(model);
        // Typed requests of Index add their row to the record of requests inside the write that applies them.
        RequestLedger.Configure(model);
        // SQLite names the storage class of a value before the provider can coerce a damaged timestamp to an integer.
        model.HasDbFunction(() => TimestampStorageClass(default)).HasName("typeof").IsBuiltIn();
        // SQLite compares text with every character, spaces at the end included.
        IndexStorageModel.CompareTextWithEquals(model);
    }

    /// <inheritdoc/>
    /// <remarks>The bytes are kept in a table of their own, in the write that commits the document.</remarks>
    protected override void StagePayload(Guid workspaceId, string shortKey, string documentId, ReadOnlyMemory<byte> bytes) =>
        DocumentPayloadTable.Stage(this, workspaceId, shortKey, documentId, bytes);

    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The database file path interpreted by the shared SQLite connection policy.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    /// <remarks>For schema verification. Storage operations receive their contexts from the registered factory.</remarks>
    internal static IndexDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) =>
        new(new DbContextOptionsBuilder<IndexDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
}
