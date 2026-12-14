using Epic.Index.Domain;

namespace Epic.Index;

/// <summary>
/// Stores a document under a generated identity, and tries another one when the store says that it is taken.
/// </summary>
/// <remarks>
/// The uploads of <see cref="IndexDocuments"/> and the typed requests of <see cref="IndexChanges"/> share this
/// rule: how many identities are tried, when cancellation is checked, and what another identity leaves as it was.
/// Each attempt is a write of its own, which the store drops on a collision. What a collision at the last attempt
/// means is left to the operation that asked, because each tells its caller in its own words.
/// </remarks>
internal static class DocumentIdentityAttempts
{
    // Random identities do not collide eight times in a row by chance, so more attempts would only hide a fault.
    private const int Limit = 8;

    /// <summary>
    /// Runs a write under one generated identity after another, until the store takes one or the limit is reached.
    /// </summary>
    /// <typeparam name="TAnswer">What the store answers.</typeparam>
    /// <param name="write">Writes the document under the identity it is given, as one commit.</param>
    /// <param name="collided">Tells whether an answer says that the identity is taken. Every other answer is final.</param>
    /// <param name="cancellationToken">Stops before the next attempt.</param>
    /// <returns>The first answer that is no collision, or the collision of the last attempt.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested before an attempt.</exception>
    internal static TAnswer Run<TAnswer>(Func<DocumentId, TAnswer> write, Func<TAnswer, bool> collided, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TAnswer answer = write(DocumentId.New());
            if (attempt == Limit || !collided(answer))
            {
                return answer;
            }
        }
    }

    /// <summary>
    /// Runs an awaited write under one generated identity after another, until the store takes one or the limit is reached.
    /// </summary>
    /// <typeparam name="TAnswer">What the store answers.</typeparam>
    /// <param name="write">Writes the document under the identity it is given, as one commit.</param>
    /// <param name="collided">Tells whether an answer says that the identity is taken. Every other answer is final.</param>
    /// <param name="cancellationToken">Stops before the next attempt.</param>
    /// <returns>The first answer that is no collision, or the collision of the last attempt.</returns>
    /// <exception cref="OperationCanceledException">Cancellation is requested before an attempt.</exception>
    internal static async Task<TAnswer> RunAsync<TAnswer>(Func<DocumentId, Task<TAnswer>> write, Func<TAnswer, bool> collided,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TAnswer answer = await write(DocumentId.New()).ConfigureAwait(false);
            if (attempt == Limit || !collided(answer))
            {
                return answer;
            }
        }
    }
}
