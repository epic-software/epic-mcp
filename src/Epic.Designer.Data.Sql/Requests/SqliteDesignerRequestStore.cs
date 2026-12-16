using Epic.Designer.Contracts;
using Epic.Requests;
using Epic.Workspace.Contracts;

namespace Epic.Designer.Data.Sql.Requests;

/// <summary>
/// Runs one operation of a Designer service as a typed request on SQLite: the operation, the row of the request in the
/// record of requests and the commit are one write.
/// </summary>
/// <remarks>
/// <para>
/// The write holds the writer lock of the database file from the lookup of the request ID to its commit. The reads and
/// writes of the Designer stores that the operation makes join it. A store of another module that writes to the same
/// file inside the operation would wait for that lock, so an operation writes through the Designer stores only.
/// </para>
/// <para>
/// The first step of the write asks the catalog whether this installation serves the workspace, as the operation
/// would. So a workspace that the limit of the operator no longer serves gets not found, for a repeat and a reused ID
/// as for a new request, and a caller learns nothing about the IDs that were used there.
/// </para>
/// </remarks>
/// <param name="work">Runs the write and lets the store calls of the operation join it.</param>
/// <param name="catalog">Resolves the workspaces this installation serves.</param>
internal sealed class SqliteDesignerRequestStore(DesignerUnitOfWork work, IWorkspaceCatalogQueryService catalog) : IDesignerRequestStore
{
    /// <inheritdoc />
    public Task<DesignerRequestWrite<T>> RunAsync<T>(RequestEntry request, RequestBudget budget, Guid workspaceId,
        Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(made);
        return work.RequestAsync(request, budget, () => Served(workspaceId, cancellationToken), operation, made, cancellationToken);
    }

    // The words are those of the services of Designer for a workspace that is not served.
    private Guid? Served(Guid workspaceId, CancellationToken cancellationToken) =>
        workspaceId != Guid.Empty && catalog.FindWorkspace(workspaceId, cancellationToken) is { } workspace
            ? workspace.Id
            : throw new DesignerNotFoundException("The workspace is unavailable.");
}
