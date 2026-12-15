namespace Epic.Index;

/// <summary>
/// Runs one read or one write of a use case as a unit on the storage of the indexes.
/// </summary>
/// <remarks>
/// <para>
/// A read sees one consistent state, whatever the number of queries it runs. A write is alone among the writes of
/// its workspace from its first query to its commit, so what it decides on what it read still holds when it commits.
/// </para>
/// <para>
/// The storage answers what is retained and keeps what a use case stages. It decides nothing: the rules are those
/// of the use case that calls it.
/// </para>
/// </remarks>
public interface IIndexUnitOfWork : IIndexReader
{
    /// <summary>
    /// Runs one write as the only write of its workspace and commits what it staged.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="scope">The workspace the write changes.</param>
    /// <param name="unconfirmed">What the caller is told to do when the commit could not be confirmed.</param>
    /// <param name="write">
    /// Reads, decides and stages. It can run more than once, and each run starts without staged changes. It calls no
    /// other service: a wait inside it is a wait of every other write of the workspace.
    /// </param>
    /// <param name="cancellationToken">Ends the write before its commit, also while it waits for its turn.</param>
    /// <returns>The answer of <paramref name="write"/>.</returns>
    /// <exception cref="IndexNotFoundException">The storage does not serve the workspace of <paramref name="scope"/>.</exception>
    /// <exception cref="IndexCommitUnknownException">The commit was asked for and not confirmed.</exception>
    /// <exception cref="IndexStorageException">The storage cannot be read or changed.</exception>
    Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
        CancellationToken cancellationToken);
}

/// <summary>
/// Allows a caller to read a workspace snapshot without requiring write access.
/// </summary>
public interface IIndexReader
{
    /// <summary>
    /// Runs the queries of one read on one consistent state of the storage.
    /// </summary>
    /// <typeparam name="T">The type of the answer.</typeparam>
    /// <param name="scope">The workspace the read is bound to.</param>
    /// <param name="read">The queries. They can run more than once and change nothing.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>The answer of <paramref name="read"/>.</returns>
    /// <exception cref="IndexNotFoundException">The storage does not serve the workspace of <paramref name="scope"/>.</exception>
    /// <exception cref="IndexStorageException">The storage cannot be read.</exception>
    Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken);
}
