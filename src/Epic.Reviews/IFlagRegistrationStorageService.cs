using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews;

/// <summary>
/// Retains raised Flags and their evidence revisions as domain state.
/// </summary>
/// <remarks>Every operation owns its context. Instances are safe for concurrent calls.</remarks>
public interface IFlagRegistrationStorageService
{
    /// <summary>
    /// Finds a committed registration before the application needs to verify a new hosted source.
    /// </summary>
    /// <returns>The retained Flag or null when the identity is absent in the committed snapshot.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    Task<RetainedFlag?> FindAsync(FlagId flagId, CancellationToken cancellationToken);

    /// <summary>
    /// Serializes competing writers and loads the Flag already retained under an identity.
    /// </summary>
    /// <param name="flagId">The caller-owned Flag identity.</param>
    /// <param name="workspaceId">The workspace whose default catalog assignment storage can recheck at admission.</param>
    /// <param name="cancellationToken">
    /// Cancels before writer acquisition starts, and cancels the read. An adapter may be unable to cancel
    /// the wait for the writer itself.
    /// </param>
    /// <returns>A transaction the caller must dispose, also when it only reads the retained Flag.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken, Guid? workspaceId = null);
}

/// <summary>
/// Holds the writer lock of one Flag until the application has decided what to retain.
/// </summary>
/// <remarks>Disposing without a write rolls back. Instances belong to one operation and are not shared.</remarks>
public interface IFlagWriteTransaction : IAsyncDisposable
{
    /// <summary>
    /// Exposes the Flag already retained under the identity, in whichever repository it was raised.
    /// </summary>
    /// <value>The retained Flag with its repository and display number, or null when the identity is new.</value>
    RetainedFlag? Retained { get; }

    /// <summary>
    /// Retains a new Flag with its evidence and assigns its display number.
    /// </summary>
    /// <param name="repositoryId">The catalog repository the Flag is raised in.</param>
    /// <param name="flag">The Raised aggregate built by the application.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>The display number storage assigned.</returns>
    /// <exception cref="ReviewConflictException">The revision identity already belongs to different evidence.</exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same Flag identity.
    /// </exception>
    Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the evidence revision of the retained Flag while it is still Raised.
    /// </summary>
    /// <param name="revised">The replacement state returned by the aggregate for the retained Flag.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>Completion after the new revision and the pointer to it committed together.</returns>
    /// <exception cref="ReviewConflictException">
    /// The Flag no longer points at the revision this transaction loaded, or the revision identity already
    /// belongs to different evidence.
    /// </exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same revision.
    /// </exception>
    Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken);
}

/// <summary>
/// Adds the facts storage keeps next to a Flag aggregate.
/// </summary>
/// <param name="Flag">The validated aggregate.</param>
/// <param name="RepositoryId">The catalog repository the Flag was raised in.</param>
/// <param name="DisplayNumber">The number storage assigned at registration.</param>
public sealed record RetainedFlag(Flag Flag, Guid RepositoryId, long DisplayNumber)
{
    /// <summary>
    /// Preserves the evidence used to acknowledge an exact replay of the original raise.
    /// </summary>
    public ConcernContentRevision RegistrationRevision { get; init; } = Flag.DraftContentRevision;
}
