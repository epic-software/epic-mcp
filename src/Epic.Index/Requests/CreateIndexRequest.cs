using Epic.Requests;

namespace Epic.Index.Requests;

/// <summary>
/// The fields of a request that starts a knowledge index.
/// </summary>
/// <param name="ShortKey">The key of the index in its workspace. It cannot change later.</param>
/// <param name="Title">The title of the index.</param>
/// <param name="Description">The description of the index, or <see langword="null"/> for none.</param>
public sealed record CreateIndexInput(string ShortKey, string Title, string? Description = null);

/// <summary>
/// The request type <c>index.create_index</c>: starts a knowledge index in a workspace.
/// </summary>
/// <remarks>
/// <para>
/// The target is the workspace. The one commit stores the index and the row of the request in the record of
/// requests, so a repeat of the same request answers with the receipt of the first, and the same ID for another
/// request is refused. An index keeps no request ID of its own.
/// </para>
/// <para>
/// An index that another door made has no row in the record of requests, so a request for its key is refused as an
/// index that already exists.
/// </para>
/// </remarks>
public sealed class CreateIndexRequest() : RequestType<IndexRequestOperations, IndexWorkspaceScope, CreateIndexInput>(TypeName, 1, "workspace")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = IndexRequestTypes.Module + ".create_index";

    private static readonly string[] s_actions = [IndexActions.Write];

    // The field of the input for each member that a rule of an index names.
    private static readonly Dictionary<string, string> s_fields = new(StringComparer.Ordinal)
    {
        ["shortKey"] = "shortKey",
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
    protected override IndexWorkspaceScope? ReadTarget(string address) => IndexAddress.ReadWorkspace(address);

    /// <inheritdoc/>
    protected override string AddressOf(IndexWorkspaceScope target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return IndexAddress.OfWorkspace(target.WorkspaceId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(IndexRequestOperations services, RequestCall<IndexWorkspaceScope, CreateIndexInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        return ValueTask.FromResult(IndexRefusals.Answer(s_fields, () => Run(services, request, cancellationToken)));
    }

    private static RequestResult Run(IndexRequestOperations services, RequestCall<IndexWorkspaceScope, CreateIndexInput> request,
        CancellationToken cancellationToken)
    {
        Guid workspaceId = request.Target.WorkspaceId;
        IndexChange change = services.Changes.CreateIndex(new(request.Entry, request.Budget), workspaceId, request.Input.ShortKey,
            request.Input.Title, request.Input.Description ?? "", cancellationToken);
        return change switch
        {
            IndexChange.Committed committed => new RequestResult.Applied(committed.Made.Effects, committed.Made.Difference, committed.Repeated)
            {
                // Only the commit itself knows that the index is empty. A repeat can arrive after documents were stored.
                Next = committed.Repeated ? null : $"The index is empty. {AddDocumentRequest.TypeName} stores a document in it."
            },
            IndexChange.Refused { Reason: IndexChangeRefusal.RequestIdReused } => IndexRefusals.RequestIdReused(RequestOutcome.Rejected),
            IndexChange.Refused { Reason: IndexChangeRefusal.AlreadyExists exists } => new RequestResult.Refused(
                RequestCode.AlreadyExists, exists.Message)
            {
                Current = new Dictionary<string, string> { ["index"] = IndexAddress.OfIndex(workspaceId, request.Input.ShortKey) },
                Next = "Use the index that exists, or send a new request with another shortKey and a new requestId."
            },
            IndexChange.Refused { Reason: IndexChangeRefusal.NotFound missing } => new RequestResult.Refused(
                RequestCode.NotFound, missing.Message),
            IndexChange.Refused => throw new InvalidOperationException("The store refused an index for a reason that an index does not have.")
        };
    }
}
