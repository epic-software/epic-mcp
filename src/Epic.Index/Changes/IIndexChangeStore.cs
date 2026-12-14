using Epic.Index.Domain;
using Epic.Requests;

namespace Epic.Index;

/// <summary>
/// What a store operation needs of a typed request beside the change itself.
/// </summary>
/// <param name="Entry">
/// What the store keeps of the request in the record of requests, in the same write as the change. The store looks
/// the request up by it first.
/// </param>
/// <param name="Budget">Draws the budget of the effect. The store calls it inside the write, once the request is known to be new.</param>
public sealed record IndexRequest(RequestEntry Entry, RequestBudget Budget);

/// <summary>
/// Commits the change of one typed request of Index in one write, with the row of the request.
/// </summary>
/// <remarks>
/// <para>
/// Every operation does the same inside one write, in this order. It looks the request up in the record of
/// requests: the same request returns what its first send made, and the same ID for another request is refused. It
/// applies the rules that depend on retained state. It draws the budget of the effect. It writes the change and adds
/// the row of the request, and commits once. A refusal writes nothing.
/// </para>
/// <para>
/// Every operation creates one thing, and a repeat answers with the address of it. A store knows that thing from the
/// request and from what the first send wrote beside the receipt: an index by the key that the request names, and a
/// document by the upload that is kept under the workspace and the request ID. A retained receipt that cannot be read
/// or that names another thing, also one of the same kind in the same index, is invalid data, which an operation
/// reports as an <see cref="IndexKeptReceiptException"/>.
/// </para>
/// <para>
/// The port is separate from <see cref="IIndexUnitOfWork"/>, which the tools of today run on through
/// <see cref="IIndexCatalogs"/>, <see cref="IIndexDocuments"/> and <see cref="IIndexDossiers"/>, and which also have an
/// implementation that forwards to a host. A typed request of this port always acts on the storage of the installation
/// it reached.
/// </para>
/// </remarks>
public interface IIndexChangeStore
{
    /// <summary>
    /// Creates an index for one request.
    /// </summary>
    /// <param name="index">The admitted index.</param>
    /// <param name="request">The request, as the store keeps it, and its budget.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>
    /// What the request made, with whether an earlier send made it, or the refusal: the request ID was used for
    /// another request, or the workspace has an index with that key.
    /// </returns>
    /// <exception cref="IndexNotFoundException">The workspace is not registered or not served here.</exception>
    /// <exception cref="IndexStorageException">The store could not be reached or holds invalid data. Nothing was written.</exception>
    /// <exception cref="IndexCommitUnknownException">The commit may or may not have happened. A repeat of the request settles it.</exception>
    IndexChange CreateIndex(KnowledgeIndex index, IndexRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Stores one document for one request, and makes its folder in the same write when the index has no folder
    /// with that name.
    /// </summary>
    /// <param name="document">The admitted document with the name of its folder.</param>
    /// <param name="request">The request, as the store keeps it, and its budget.</param>
    /// <param name="cancellationToken">Cancels the write before it commits.</param>
    /// <returns>
    /// What the request made, with whether an earlier send made it, or the refusal: the request ID was used for
    /// another request or for an upload, the index does not exist, the folder has a document with that filename, or
    /// the candidate identity of the document is taken.
    /// </returns>
    /// <exception cref="IndexRuleException">The name of the folder breaks a rule of the index.</exception>
    /// <exception cref="IndexNotFoundException">The workspace is not registered or not served here.</exception>
    /// <exception cref="IndexStorageException">The store could not be reached or holds invalid data. Nothing was written.</exception>
    /// <exception cref="IndexCommitUnknownException">The commit may or may not have happened. A repeat of the request settles it.</exception>
    IndexChange AddDocument(AdmittedDocument document, IndexRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// What a store answers for the change of one typed request: it is committed, or it is refused and nothing was written.
/// </summary>
public closed record class IndexChange
{
    private IndexChange() { }

    /// <summary>
    /// The change is committed, by this call or by an earlier send of the same request.
    /// </summary>
    /// <param name="Made">What the request made, as the record of requests keeps it.</param>
    /// <param name="Repeated">True when an earlier send committed the request and this call changed nothing.</param>
    public sealed record Committed(RequestMade Made, bool Repeated) : IndexChange;

    /// <summary>
    /// The change is refused, and this call wrote nothing.
    /// </summary>
    /// <param name="Reason">Why.</param>
    public sealed record Refused(IndexChangeRefusal Reason) : IndexChange;
}

/// <summary>
/// Why a store refused the change of a typed request.
/// </summary>
public closed record class IndexChangeRefusal
{
    private IndexChangeRefusal() { }

    /// <summary>
    /// The request ID was used before, for another request or through another door.
    /// </summary>
    public sealed record RequestIdReused : IndexChangeRefusal;

    /// <summary>
    /// Something with that key or name exists already.
    /// </summary>
    /// <param name="Message">What exists, in a sentence for the caller.</param>
    public sealed record AlreadyExists(string Message) : IndexChangeRefusal;

    /// <summary>
    /// What the request addresses does not exist.
    /// </summary>
    /// <param name="Message">What is missing, in a sentence for the caller.</param>
    public sealed record NotFound(string Message) : IndexChangeRefusal;

    /// <summary>
    /// The candidate identity of the document is taken. The application tries another candidate.
    /// </summary>
    public sealed record IdentityCollision : IndexChangeRefusal;
}
