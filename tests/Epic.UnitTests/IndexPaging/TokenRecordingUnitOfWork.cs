using Epic.Index;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Passes every read and write on to a unit of work and notes the token of each read and of each call that the read
/// makes on a repository.
/// </summary>
/// <param name="inner">The unit of work that runs the reads and the writes.</param>
internal sealed class TokenRecordingUnitOfWork(IIndexUnitOfWork inner) : IIndexUnitOfWork
{
    /// <summary>
    /// Gets the calls in the order they came: <c>ReadAsync</c> for a read, and the name of the repository and its member
    /// for a call inside a read, each with its token.
    /// </summary>
    internal List<(string Call, CancellationToken Token)> Calls { get; } = [];

    /// <inheritdoc/>
    public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexSession, Task<T>> read, CancellationToken cancellationToken)
    {
        Calls.Add(("ReadAsync", cancellationToken));
        return inner.ReadAsync(scope, session => read(new TokenRecordingSession(session, Calls)), cancellationToken);
    }

    /// <inheritdoc/>
    public Task<T> WriteAsync<T>(IndexScope scope, string unconfirmed, Func<IIndexSession, Task<IndexWrite<T>>> write,
        CancellationToken cancellationToken) =>
        inner.WriteAsync(scope, unconfirmed, write, cancellationToken);
}
