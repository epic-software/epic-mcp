using Epic.Requests;

namespace Epic.Designer.Data.Sql.Requests;

/// <summary>
/// Runs one operation of a Designer service as a typed request on SQLite: the operation, the row of the request in the
/// record of requests and the commit are one write.
/// </summary>
/// <remarks>
/// The write holds the writer lock of the database file from the lookup of the request ID to its commit. The reads and
/// writes of the Designer stores that the operation makes join it. A store of another module that writes to the same
/// file inside the operation would wait for that lock, so an operation writes through the Designer stores only.
/// </remarks>
/// <param name="work">Runs the write and lets the store calls of the operation join it.</param>
internal sealed class SqliteDesignerRequestStore(DesignerUnitOfWork work) : IDesignerRequestStore
{
    /// <inheritdoc />
    public Task<DesignerRequestWrite<T>> RunAsync<T>(RequestEntry request, RequestBudget budget, Guid workspaceId,
        Func<CancellationToken, Task<T>> operation, Func<T, RequestMade> made, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(made);
        return work.RequestAsync(request, budget, workspaceId, operation, made, cancellationToken);
    }
}
