using Epic.Index.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework;

/// <summary>
/// The context the repositories of the indexes work on, whatever database keeps the rows.
/// </summary>
/// <remarks>
/// <para>
/// A storage derives its own context and supplies what differs between databases. It configures the model with
/// <see cref="IndexStorageModel.Configure"/> and adds its own conventions. It maps <see cref="TimestampStorageClass"/>
/// to a function of its database. It compares the keys of the model exactly, also where its database would ignore
/// case or spaces at the end. It overrides <see cref="StagePayload"/> when it keeps the bytes of a document with its row.
/// </para>
/// <para>
/// Rows are immutable records that operations add or update in the database, so a storage reads them without tracking.
/// </para>
/// </remarks>
/// <param name="options">The options of the derived context.</param>
public abstract class IndexDataContext(DbContextOptions options) : DbContext(options)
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
    /// The original bytes of every document, in a storage whose model has their table.
    /// </summary>
    internal DbSet<IndexDocumentPayloadRow> IndexDocumentPayloads => Set<IndexDocumentPayloadRow>();

    /// <summary>
    /// The summary reservations, at most one per document, in a storage whose model has their table.
    /// </summary>
    internal DbSet<IndexSummaryRequestRow> IndexSummaryRequests => Set<IndexSummaryRequestRow>();

    /// <summary>
    /// The receipts of committed uploads, by upload identity.
    /// </summary>
    internal DbSet<IndexUploadReceiptRow> IndexUploadReceipts => Set<IndexUploadReceiptRow>();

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

    /// <summary>
    /// Answers, inside a query, how the database stores a timestamp.
    /// </summary>
    /// <param name="timestamp">The column to ask about.</param>
    /// <returns>
    /// "integer" for a timestamp that is stored as UTC ticks, "null" for none, and another name for a value that the
    /// database kept in a form that cannot be a timestamp.
    /// </returns>
    /// <remarks>
    /// A storage maps this function in its model. A database that cannot keep a damaged timestamp answers "integer"
    /// for every value that is not null.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The function is called outside a database query.</exception>
    public static string TimestampStorageClass(DateTimeOffset? timestamp) =>
        throw new InvalidOperationException("The storage class of a timestamp is only available in a database query.");

    /// <summary>
    /// Rejects a retained timestamp that the database did not keep as UTC ticks.
    /// </summary>
    /// <param name="storageClass">The answer of <see cref="TimestampStorageClass"/> for the timestamp.</param>
    /// <param name="nullable">True when the timestamp may be absent.</param>
    /// <exception cref="InvalidDataException">The timestamp is kept in another form.</exception>
    internal static void RequireTimestampStorage(string storageClass, bool nullable = false)
    {
        if (storageClass != "integer" && !(nullable && storageClass == "null"))
        {
            throw new InvalidDataException("A retained timestamp is not stored as integer UTC ticks.");
        }
    }

    /// <summary>
    /// Stages the bytes of a document together with its row, for a storage that commits both in one transaction.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The document the bytes belong to.</param>
    /// <param name="bytes">The original bytes of the document.</param>
    /// <remarks>Does nothing here: a storage that keeps the bytes elsewhere has kept them before the write began.</remarks>
    protected internal virtual void StagePayload(Guid workspaceId, string shortKey, string documentId, ReadOnlyMemory<byte> bytes)
    {
    }
}
