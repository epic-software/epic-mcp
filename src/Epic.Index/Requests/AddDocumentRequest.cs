using Epic.Requests;

namespace Epic.Index.Requests;

/// <summary>
/// The fields of a request that stores one Markdown document.
/// </summary>
/// <param name="Folder">The name of the folder. The index gets the folder when it has none with that name.</param>
/// <param name="FileName">The filename, ending in .md and unused in the folder.</param>
/// <param name="Content">The Markdown as text.</param>
/// <param name="Title">The title, or <see langword="null"/> for the filename without .md.</param>
/// <param name="Description">The description, or <see langword="null"/> for none.</param>
public sealed record AddDocumentInput(string Folder, string FileName, string Content, string? Title = null, string? Description = null);

/// <summary>
/// The request type <c>index.add_document</c>: stores one Markdown document in an index and makes its folder when
/// the index has none with that name.
/// </summary>
/// <remarks>
/// <para>
/// The target is the index. The one commit stores the folder when it is missing, the document, its bytes, an
/// upload receipt under the request ID, which is also the upload ID of the store, and the row of the request in the
/// record of requests. A repeat of the same request answers with the receipt of the first, and the same ID for
/// another request, or for an upload through another door, is refused.
/// </para>
/// <para>
/// A refusal by the store settles that nothing of the request is committed, also not by an earlier send, so its
/// outcome is <see cref="RequestOutcome.NotCommitted"/>, as it is for an upload through the other doors.
/// </para>
/// <para>
/// A folder has no address, so the receipt names the document as its one effect and the folder in its difference,
/// which also says when the folder was made for this document.
/// </para>
/// </remarks>
public sealed class AddDocumentRequest() : RequestType<IndexRequestOperations, IndexDestination, AddDocumentInput>(TypeName, 1, "index")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = IndexRequestTypes.Module + ".add_document";

    private static readonly string[] s_actions = [IndexActions.Write];

    // The field of the input for each member that a rule of a folder, of a document or of its content names.
    private static readonly Dictionary<string, string> s_fields = new(StringComparer.Ordinal)
    {
        ["folderName"] = "folder",
        ["name"] = "folder",
        ["originalFileName"] = "fileName",
        ["content"] = "content",
        ["contentText"] = "content",
        ["title"] = "title",
        ["description"] = "description"
    };

    /// <inheritdoc/>
    /// <remarks>
    /// A standalone and a connected installation offer the type and demand <see cref="IndexActions.Write"/>. A shared
    /// host does not offer it yet.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a known kind.</exception>
    public override IReadOnlyList<string>? ActionsIn(InstallationKind kind) => kind switch
    {
        InstallationKind.Standalone or InstallationKind.Connected => s_actions,
        InstallationKind.Shared => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <inheritdoc/>
    protected override IndexDestination? ReadTarget(string address) => IndexAddress.ReadIndex(address);

    /// <inheritdoc/>
    protected override string AddressOf(IndexDestination target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return IndexAddress.OfIndex(target.WorkspaceId, target.ShortKey);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(IndexRequestOperations services, RequestCall<IndexDestination, AddDocumentInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(IndexRefusals.Answer(s_fields, () => Run(services, request, cancellationToken)));
    }

    private static RequestResult Run(IndexRequestOperations services, RequestCall<IndexDestination, AddDocumentInput> request,
        CancellationToken cancellationToken)
    {
        AddDocumentInput input = request.Input;
        IndexChange change = services.Changes.AddDocument(new(request.Entry, request.Budget), request.Target, input.Folder, input.FileName,
            input.Content, input.Title, input.Description, cancellationToken);
        return change switch
        {
            IndexChange.Committed committed => new RequestResult.Applied(committed.Made.Effects, committed.Made.Difference, committed.Repeated),
            IndexChange.Refused { Reason: IndexChangeRefusal.RequestIdReused } =>
                IndexRefusals.RequestIdReused(RequestOutcome.NotCommitted),
            IndexChange.Refused { Reason: IndexChangeRefusal.AlreadyExists exists } => new RequestResult.Refused(
                RequestCode.AlreadyExists, exists.Message)
            {
                Outcome = RequestOutcome.NotCommitted,
                Next = "A document never changes after it is stored. Send a new request with another fileName and a new requestId."
            },
            IndexChange.Refused { Reason: IndexChangeRefusal.NotFound missing } => new RequestResult.Refused(
                RequestCode.NotFound, missing.Message)
            {
                Outcome = RequestOutcome.NotCommitted
            },
            // The application tries another candidate, so this reason does not reach a handler.
            IndexChange.Refused { Reason: IndexChangeRefusal.IdentityCollision } =>
                throw new InvalidOperationException("A collision of document identities reached the handler.")
        };
    }
}
