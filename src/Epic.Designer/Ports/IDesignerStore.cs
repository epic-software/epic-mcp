namespace Epic.Designer;

/// <summary>
/// Runs one read operation against a committed snapshot.
/// </summary>
public interface IDesignerReadStore<TReader>
{
    /// <summary>
    /// Uses the read port for this workflow within one snapshot.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="workspaceId">The workspace the operation runs in.</param>
    /// <param name="read">Reads through the port of the operation. It may run more than once.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The answer of <paramref name="read"/>.</returns>
    Task<T> ReadAsync<T>(Guid workspaceId, Func<TReader, Task<T>> read, CancellationToken cancellationToken);
}

/// <summary>
/// Commits a workflow using only its own write port.
/// </summary>
public interface IDesignerStore<TReader, TWriter> : IDesignerReadStore<TReader> where TWriter : TReader
{
    /// <summary>
    /// Runs the workflow and commits its changes atomically.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="workspaceId">
    /// The workspace the operation runs in. A storage that orders the writes of a workspace takes the turn of this
    /// workspace before <paramref name="write"/> starts.
    /// </param>
    /// <param name="write">
    /// Reads, decides and stages changes through the port of the operation. It may run more than once, so it uses
    /// only the port it is given and keeps nothing from an earlier run.
    /// </param>
    /// <param name="cancellationToken">Ends the write before its commit.</param>
    /// <returns>The answer of <paramref name="write"/>.</returns>
    Task<T> WriteAsync<T>(Guid workspaceId, Func<TWriter, Task<T>> write, CancellationToken cancellationToken);
}
