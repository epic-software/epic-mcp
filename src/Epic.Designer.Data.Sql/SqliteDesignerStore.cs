namespace Epic.Designer.Data.Sql;

/// <summary>
/// Creates a workflow reader for the current snapshot.
/// </summary>
/// <remarks>
/// A read sees one snapshot of the whole database file of an installation, so the workspace of an operation selects
/// nothing here.
/// </remarks>
internal sealed class SqliteDesignerReadStore<TReader>(DesignerUnitOfWork work, Func<DesignerDbContext, TReader> create)
    : IDesignerReadStore<TReader>
{
    /// <inheritdoc />
    public Task<T> ReadAsync<T>(Guid workspaceId, Func<TReader, Task<T>> read, CancellationToken cancellationToken) =>
        work.ReadAsync(db => read(create(db)), cancellationToken);
}

/// <summary>
/// Creates the workflow writer inside the same transaction used for its reads.
/// </summary>
/// <remarks>
/// A write holds the writer lock of the database file from its first query to its commit, so it is alone among the
/// writes of every workspace, which is more than the port asks. The workspace of an operation selects nothing here.
/// </remarks>
internal sealed class SqliteDesignerStore<TReader, TWriter>(DesignerUnitOfWork work, Func<DesignerDbContext, TWriter> create)
    : IDesignerStore<TReader, TWriter> where TWriter : TReader
{
    /// <inheritdoc />
    public Task<T> ReadAsync<T>(Guid workspaceId, Func<TReader, Task<T>> read, CancellationToken cancellationToken) =>
        work.ReadAsync(db => read(create(db)), cancellationToken);

    /// <inheritdoc />
    public Task<T> WriteAsync<T>(Guid workspaceId, Func<TWriter, Task<T>> write, CancellationToken cancellationToken) =>
        work.WriteAsync(db => write(create(db)), cancellationToken);
}
