using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Runs each checkout use case against its own SQLite context, as one snapshot or as one write under the writer lock.
/// </summary>
/// <remarks>
/// Every operation gets a new <see cref="WorkspaceCheckoutSession"/>, which applies the operator's
/// workspace limit and rebuilds the aggregates. A write commits what the use case staged through the
/// session when the lambda returns, and nothing when it throws. Instances hold no mutable state and are
/// safe for concurrent calls.
/// </remarks>
/// <param name="work">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit applied to every operation.</param>
internal sealed class SqliteWorkspaceCheckoutStore(WorkspaceUnitOfWork work, WorkspaceAccess access) : IWorkspaceCheckoutStore
{
    /// <inheritdoc/>
    public T Read<T>(Func<IWorkspaceCheckoutReader, T> read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        return work.Read(db => read(new WorkspaceCheckoutSession(db, access, cancellationToken)), cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>The writer lock is held from before the first read of the use case until its commit.</remarks>
    public T Write<T>(Func<IWorkspaceCheckoutWriter, T> write, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);
        return work.Write(db => write(new WorkspaceCheckoutSession(db, access, cancellationToken)), cancellationToken);
    }
}
