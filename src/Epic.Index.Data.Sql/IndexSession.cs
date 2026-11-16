using Epic.Index.Data.Sql.Stores;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Gives one unit of work the stores that share its context.
/// </summary>
/// <remarks>
/// The stores are created here and not by the service container: they are bound to the context of exactly one
/// operation and must not outlive it. The context itself is not handed out; every query and every staged row
/// goes through a store. A session belongs to one operation and is not safe for concurrent use.
/// </remarks>
internal sealed class IndexSession
{
    /// <summary>
    /// Binds the stores to the context of the operation.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    internal IndexSession(IndexDbContext db)
    {
        Indexes = new IndexStore(db);
        Folders = new FolderStore(db);
        Documents = new DocumentStore(db, Indexes, Folders);
        SummaryRequests = new SummaryRequestStore(db);
        Pins = new PinStore(db);
        DossierRevisions = new DossierRevisionStore(db, Documents);
    }

    /// <summary>
    /// Looks up, lists and stages indexes.
    /// </summary>
    internal IndexStore Indexes { get; }

    /// <summary>
    /// Looks up, lists and stages the folders of an index.
    /// </summary>
    internal FolderStore Folders { get; }

    /// <summary>
    /// Admits, reads and lists documents, with their bytes and upload receipts.
    /// </summary>
    internal DocumentStore Documents { get; }

    /// <summary>
    /// Finds, reserves and completes summary reservations.
    /// </summary>
    internal SummaryRequestStore SummaryRequests { get; }

    /// <summary>
    /// Stages the page and statement revisions a composition pins.
    /// </summary>
    internal PinStore Pins { get; }

    /// <summary>
    /// Finds saved dossier revisions and stages new ones.
    /// </summary>
    internal DossierRevisionStore DossierRevisions { get; }
}
