using Epic.Requests;

namespace Epic.Index.Requests;

/// <summary>
/// Groups the application operations that the request types of Index run on, for one storage.
/// </summary>
/// <remarks>
/// The pipeline hands this to the handler of a request type with each request. A request type that needs another
/// part of Index, such as the dossiers, adds that part here.
/// </remarks>
/// <param name="Changes">Commits the changes that a typed request makes.</param>
public sealed record IndexRequestOperations(IndexChanges Changes);

/// <summary>
/// Lists the request types of Index.
/// </summary>
public static class IndexRequestTypes
{
    /// <summary>
    /// What every request type of Index starts with, and what its list of request types is read by.
    /// </summary>
    public const string Module = "index";

    /// <summary>
    /// Gets every request type of Index, in the order a caller reads them. A kind of installation offers the ones
    /// that state actions for it.
    /// </summary>
    public static IReadOnlyList<RequestType<IndexRequestOperations>> All { get; } = [new CreateIndexRequest(), new AddDocumentRequest()];
}
