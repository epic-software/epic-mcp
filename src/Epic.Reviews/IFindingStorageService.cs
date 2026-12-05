using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews;

/// <summary>
/// Retains and reads Findings as domain state, independently of the storage provider and of any wire shape.
/// </summary>
/// <remarks>
/// A host limited to selected workspaces sees only Findings of repositories in those workspaces. Every
/// operation owns its context; instances are safe for concurrent calls.
/// </remarks>
public interface IFindingStorageService
{
    /// <summary>
    /// Serializes competing writers and loads what is already retained under an operation key.
    /// </summary>
    /// <param name="operationKey">The caller's replay identity.</param>
    /// <param name="repositoryId">The catalog repository the registration targets.</param>
    /// <param name="cancellationToken">
    /// Cancels before writer acquisition starts, and cancels the read. An adapter may be unable to cancel
    /// the wait for the writer itself.
    /// </param>
    /// <returns>A transaction the caller must dispose, also when it only reads the retained registration.</returns>
    /// <exception cref="ReviewValidationException">The repository lies outside the workspaces this host may use.</exception>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    Task<IFindingRegistrationTransaction> BeginRegistrationAsync(OperationKey operationKey, Guid repositoryId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one Finding with both pinned revisions, its registration key and its retained pull request.
    /// </summary>
    /// <param name="id">A retained identity, or a display identity such as FND-0001.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The validated Finding, or null when no visible Finding matches.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or retained evidence fails validation.</exception>
    Task<RetainedFinding?> FindAsync(string id, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the most recent Findings by their current authored title and description.
    /// </summary>
    /// <param name="text">A title or description filter, matched without case; null or blank means no filter.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>At most 100 listings ordered by creation time descending, then by identity.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable.</exception>
    Task<IReadOnlyList<FindingListing>> QueryAsync(string? text, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps revision writes separate from Finding registration and queries.
/// </summary>
public interface IFindingRevisionStorageService
{
    /// <summary>
    /// Advances the current evidence of a Finding and keeps its initial evidence.
    /// </summary>
    /// <param name="id">The retained Finding identity, resolved within the adapter's workspace scope.</param>
    /// <param name="revision">The new immutable evidence in the same repository.</param>
    /// <param name="updatedAt">The transition time, no earlier than the last transition.</param>
    /// <param name="cancellationToken">Honored before the write commits.</param>
    /// <returns>True when the current revision changed; false for a replay of the current revision.</returns>
    /// <exception cref="ReviewNotFoundException">No visible Finding has this identity.</exception>
    /// <exception cref="ReviewConflictException">
    /// Another writer changed the Finding first, or the revision identity already belongs to different evidence.
    /// </exception>
    /// <exception cref="ReviewStorageException">The store is unavailable or holds invalid data.</exception>
    Task<bool> ReviseAsync(FindingId id, ConcernContentRevision revision, DateTimeOffset updatedAt, CancellationToken cancellationToken);
}

/// <summary>
/// Holds the writer lock of one registration until the application has decided what to retain.
/// </summary>
/// <remarks>Disposing without a commit rolls back. Instances belong to one operation and are not shared.</remarks>
public interface IFindingRegistrationTransaction : IAsyncDisposable
{
    /// <summary>
    /// Exposes the registration already retained under the operation key.
    /// </summary>
    /// <value>The retained fingerprint and Finding, or null when the key is new.</value>
    RetainedRegistration? Retained { get; }

    /// <summary>
    /// Retains the Finding, its evidence, its replay receipt and its pull request observation together.
    /// </summary>
    /// <param name="finding">The new Finding, with identity and creation time assigned by the application.</param>
    /// <param name="fingerprint">The 32-byte request fingerprint to retain for replays.</param>
    /// <param name="pullRequest">The observation to retain and link, or null.</param>
    /// <param name="cancellationToken">Cancels before commit; an acknowledged commit stays durable.</param>
    /// <returns>Completion after everything committed.</returns>
    /// <exception cref="ReviewConflictException">A revision identity already belongs to different evidence.</exception>
    /// <exception cref="ReviewStorageException">
    /// The store is unavailable, or the commit outcome is unknown and must be reconciled with the same operation key.
    /// </exception>
    Task CommitAsync(DomainFinding finding, ReadOnlyMemory<byte> fingerprint, PullRequest? pullRequest, CancellationToken cancellationToken);
}

/// <summary>
/// Pairs a retained registration with the fingerprint of the request that created it.
/// </summary>
/// <param name="Fingerprint">The 32-byte fingerprint retained with the operation key.</param>
/// <param name="Finding">The Finding the original request established, with its initial evidence loaded.</param>
public sealed record RetainedRegistration(ReadOnlyMemory<byte> Fingerprint, DomainFinding Finding);

/// <summary>
/// Adds the facts storage keeps next to a Finding aggregate.
/// </summary>
/// <param name="Finding">The validated aggregate.</param>
/// <param name="OperationKey">The key of the registration that created it, or null for an accepted Flag.</param>
/// <param name="PullRequest">The retained pull request observation, or null.</param>
public sealed record RetainedFinding(DomainFinding Finding, string? OperationKey, PullRequest? PullRequest);

/// <summary>
/// Describes one Finding in a list without loading its evidence.
/// </summary>
/// <param name="Id">The retained Finding identity.</param>
/// <param name="OperationKey">The key of the registration that created it, or null.</param>
/// <param name="Title">The current authored title.</param>
/// <param name="Description">The current authored description.</param>
/// <param name="RegisteredAt">The original creation time and offset.</param>
public sealed record FindingListing(FindingId Id, string? OperationKey, string Title, string Description, DateTimeOffset RegisteredAt);
