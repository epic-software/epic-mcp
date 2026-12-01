namespace Epic.Designer;

/// <summary>
/// Runs one read operation against a committed snapshot.
/// </summary>
public interface IDesignerReadStore<TReader>
{
    /// <summary>
    /// Uses the read port for this workflow within one snapshot.
    /// </summary>
    T Read<T>(Func<TReader, T> read, CancellationToken cancellationToken);
}

/// <summary>
/// Commits a workflow using only its own write port.
/// </summary>
public interface IDesignerStore<TReader, TWriter> : IDesignerReadStore<TReader> where TWriter : TReader
{
    /// <summary>
    /// Runs the workflow and commits its changes atomically.
    /// </summary>
    T Write<T>(Func<TWriter, T> write, CancellationToken cancellationToken);
}
