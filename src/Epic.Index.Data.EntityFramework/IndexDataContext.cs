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
/// to a function of its database, and <see cref="SameText"/> to a comparison that sees every character
/// (<see cref="IndexStorageModel.CompareTextWithEquals"/> does it for a database whose <c>=</c> is such a comparison).
/// It overrides <see cref="StagePayload"/> when it keeps the bytes of a document with its row.
/// </para>
/// <para>
/// The unique indexes and the relations between the tables compare as the columns of the storage do. A storage
/// gives the columns of its keys a comparison that sees case, accents and the width of a character, so that a unique
/// index refuses exactly the keys that <see cref="SameText"/> finds taken. The spaces at the end of a text need no
/// such care in a column: no stored key ends in one. The key of an index and the identity of a document have a fixed
/// form, and a name of a folder or of a file is admitted without a space at its end. What a caller gives is another
/// matter, and that is what <see cref="SameText"/> is for.
/// </para>
/// <para>
/// The context declares no set for the bytes of documents or for the summary reservations. EF Core adds the entity type
/// of every set of a context to its model, so a storage that leaves those tables out would get them without a key.
/// The classes that use them take their set from the model.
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
    /// Answers, inside a query, whether a stored text and a given text are the same, character for character.
    /// </summary>
    /// <param name="stored">The column that keeps the text.</param>
    /// <param name="given">The text the caller gives.</param>
    /// <returns>
    /// True when both texts are the same sequence of characters, as an ordinal comparison finds: the same length, and
    /// no difference in case, in accents, in the width of a character or in spaces at the end.
    /// </returns>
    /// <remarks>
    /// <para>
    /// A storage maps this function in its model. The repositories use it wherever a rule of the application depends
    /// on a stored text being the text a caller gave: the key of an index, the name of a folder or of a file, and the
    /// title and the text of an unchanged page. The identity of a document is compared with <c>==</c>, because the
    /// application admits it in its one fixed form before any query.
    /// </para>
    /// <para>
    /// A database that compares text without the spaces at its end finds the index <c>abc</c> for the key
    /// <c>"abc "</c> when a query compares with <c>==</c>, and takes a page whose text differs only in spaces at the
    /// end for an unchanged page, so the change of its author is lost. A database that ignores case or accents does
    /// the same with a title. The storage of such a database maps this function to a binary comparison, together
    /// with whatever its database needs to see the spaces at the end.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">The function is called outside a database query.</exception>
    public static bool SameText(string stored, string given) =>
        throw new InvalidOperationException("The exact comparison of texts is only available in a database query.");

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
