using Epic.Index;

namespace Epic.UnitTests.IndexPaging;

/// <summary>
/// Records cancellation tokens at the read boundary and at each subsequent query.
/// </summary>
/// <param name="inner">The reader whose calls are recorded.</param>
internal sealed class TokenRecordingUnitOfWork(IIndexReader inner) : IIndexReader
{
    /// <summary>
    /// Gets the calls in the order they came: <c>ReadAsync</c> for a read, and the name of the repository and its member
    /// for a call inside a read, each with its token.
    /// </summary>
    internal List<(string Call, CancellationToken Token)> Calls { get; } = [];

    /// <inheritdoc/>
    public Task<T> ReadAsync<T>(IndexScope scope, Func<IIndexReadSession, Task<T>> read, CancellationToken cancellationToken)
    {
        Calls.Add(("ReadAsync", cancellationToken));
        return inner.ReadAsync(scope, session => read(new TokenRecordingSession(session, Calls)), cancellationToken);
    }
}
