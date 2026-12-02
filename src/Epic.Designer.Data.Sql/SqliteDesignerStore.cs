namespace Epic.Designer.Data.Sql;

/// <summary>
/// Creates a workflow reader for the current snapshot.
/// </summary>
internal sealed class SqliteDesignerReadStore<TReader>(DesignerUnitOfWork work, Func<DesignerDbContext, TReader> create)
    : IDesignerReadStore<TReader>
{
    /// <inheritdoc />
    public T Read<T>(Func<TReader, T> read, CancellationToken cancellationToken) => work.Read(db => read(create(db)), cancellationToken);
}

/// <summary>
/// Creates the workflow writer inside the same transaction used for its reads.
/// </summary>
internal sealed class SqliteDesignerStore<TReader, TWriter>(DesignerUnitOfWork work, Func<DesignerDbContext, TWriter> create)
    : IDesignerStore<TReader, TWriter> where TWriter : TReader
{
    /// <inheritdoc />
    public T Read<T>(Func<TReader, T> read, CancellationToken cancellationToken) => work.Read(db => read(create(db)), cancellationToken);

    /// <inheritdoc />
    public T Write<T>(Func<TWriter, T> write, CancellationToken cancellationToken) => work.Write(db => write(create(db)), cancellationToken);
}
