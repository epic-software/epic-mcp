using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;

namespace Epic.Reviews;

/// <summary>
/// Reads what may be published for a Finding: its repository, its revisions and its retained pull request.
/// </summary>
/// <remarks>
/// Both publishers, the comment and the issue, start from this read, so neither depends on the storage of the
/// other. Every operation owns its context; instances are safe for concurrent calls.
/// </remarks>
public interface IFindingPublicationTargetReader
{
    /// <summary>
    /// Reads the revisions and the retained pull request of one Finding from a single committed state.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define the scope.</param>
    /// <param name="findingId">The retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The publication target, or null when the Finding is absent or belongs to another workspace.</returns>
    /// <exception cref="ReviewStorageException">The store is unavailable or retained evidence fails validation.</exception>
    Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken);
}

/// <summary>
/// Describes what a publication for a Finding may cite and where it belongs.
/// </summary>
/// <param name="RepositoryId">The catalog repository the Finding belongs to.</param>
/// <param name="InitialRevision">The initial evidence, verified against its digest.</param>
/// <param name="CurrentRevision">The current evidence, verified against its digest.</param>
/// <param name="PullRequest">The retained pull request, or null when the Finding has none.</param>
public sealed record FindingPublicationTarget(Guid RepositoryId, ConcernContentRevision InitialRevision,
    ConcernContentRevision CurrentRevision, PullRequestIdentity? PullRequest)
{
    /// <summary>
    /// Identifies the durable owner whose activity lease protects the retained evidence and receipts.
    /// </summary>
    public Guid? OwnerWorkspaceId { get; init; }

    /// <summary>
    /// Selects the revision a publication names: the current one or the initial one, and no other.
    /// </summary>
    /// <param name="revisionId">The revision identity the author selected.</param>
    /// <returns>The matching retained revision.</returns>
    /// <exception cref="ReviewConflictException">The Finding no longer has a revision with this identity.</exception>
    public ConcernContentRevision SelectRevision(string revisionId)
    {
        if (revisionId == CurrentRevision.Reference.RevisionId.Value)
        {
            return CurrentRevision;
        }

        return revisionId == InitialRevision.Reference.RevisionId.Value
            ? InitialRevision
            : throw new ReviewConflictException("The selected Finding revision is no longer available. Refresh the Finding.");
    }
}
