using Epic.Index.Data.Sql.Rows;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Keeps this module's tracking and mapping independent of other modules' models.
/// </summary>
/// <remarks>
/// The typed query roots are internal because the rows are. Every table is named by its configuration,
/// so the name of a root does not name a table.
/// </remarks>
internal sealed class IndexDbContext(DbContextOptions<IndexDbContext> options) : DbContext(options)
{
    /// <summary>
    /// The indexes, one per workspace and key.
    /// </summary>
    internal DbSet<IndexRow> Indexes => Set<IndexRow>();

    /// <summary>
    /// The folders of every index.
    /// </summary>
    internal DbSet<IndexFolderRow> IndexFolders => Set<IndexFolderRow>();

    /// <summary>
    /// The documents of every index, without their bytes.
    /// </summary>
    internal DbSet<IndexDocumentRow> IndexDocuments => Set<IndexDocumentRow>();

    /// <summary>
    /// The original bytes of every document.
    /// </summary>
    internal DbSet<IndexDocumentPayloadRow> IndexDocumentPayloads => Set<IndexDocumentPayloadRow>();

    /// <summary>
    /// The summary reservations, at most one per document.
    /// </summary>
    internal DbSet<IndexSummaryRequestRow> IndexSummaryRequests => Set<IndexSummaryRequestRow>();

    /// <summary>
    /// The receipts of committed uploads, by upload identity.
    /// </summary>
    internal DbSet<IndexUploadReceiptRow> IndexUploadReceipts => Set<IndexUploadReceiptRow>();

    /// <summary>
    /// The receipts of completed publishes, by plan.
    /// </summary>
    internal DbSet<IndexPublishReceiptRow> IndexPublishReceipts => Set<IndexPublishReceiptRow>();

    /// <summary>
    /// The dossier identities and the index each belongs to.
    /// </summary>
    internal DbSet<DossierRow> Dossiers => Set<DossierRow>();

    /// <summary>
    /// The page identities and the dossier each belongs to.
    /// </summary>
    internal DbSet<DossierRecordingRow> DossierRecordings => Set<DossierRecordingRow>();

    /// <summary>
    /// The immutable revisions of dossier pages.
    /// </summary>
    internal DbSet<DossierRecordingRevisionRow> DossierRecordingRevisions => Set<DossierRecordingRevisionRow>();

    /// <summary>
    /// The immutable revisions of dossier statements.
    /// </summary>
    internal DbSet<DossierStatementRevisionRow> DossierStatementRevisions => Set<DossierStatementRevisionRow>();

    /// <summary>
    /// The saved compositions of every dossier, in sequence.
    /// </summary>
    internal DbSet<DossierRevisionRow> DossierRevisions => Set<DossierRevisionRow>();

    /// <summary>
    /// The subpages each saved composition pins, in order.
    /// </summary>
    internal DbSet<DossierPageLinkRow> DossierPageLinks => Set<DossierPageLinkRow>();

    /// <summary>
    /// The documents each saved composition attaches.
    /// </summary>
    internal DbSet<DossierSourceRow> DossierSources => Set<DossierSourceRow>();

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
        model.HasDbFunction(() => TimestampStorageClass(default)).HasName("typeof").IsBuiltIn();
    }

    /// <summary>
    /// Reads the SQLite storage class before the provider can coerce a damaged timestamp to an integer.
    /// </summary>
    internal static string TimestampStorageClass(DateTimeOffset? timestamp) =>
        throw new InvalidOperationException("The SQLite storage class is only available in a database query.");

    /// <summary>
    /// Rejects retained timestamps whose storage class cannot represent UTC ticks.
    /// </summary>
    internal static void RequireTimestampStorage(string storageClass, bool nullable = false)
    {
        if (storageClass != "integer" && !(nullable && storageClass == "null"))
        {
            throw new InvalidDataException("A SQLite timestamp is not stored as integer UTC ticks.");
        }
    }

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
