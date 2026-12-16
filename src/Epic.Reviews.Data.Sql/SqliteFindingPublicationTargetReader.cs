using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Reads from SQLite what may be published for a Finding, inside the workspace the caller selected.
/// </summary>
/// <param name="unitOfWork">Runs each read with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteFindingPublicationTargetReader(ReviewsUnitOfWork unitOfWork, IWorkspaceRepositoryAssignments catalog)
    : IFindingPublicationTargetReader
{
    /// <inheritdoc />
    public Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        return unitOfWork.ReadAsync<FindingPublicationTarget?>(
            db =>
            {
                Guid[] repositories = catalog.ListRepositoryIds(workspaceId, cancellationToken);
                FindingRow? row = db.FindingStore
                    .FindWithRevisions(findingId.Value, repositories, cancellationToken);
                if (row is null)
                {
                    return null;
                }

                PullRequestRow? observed = db.PullRequestStore.FindLinked(row.PullRequestId, cancellationToken);
                (ConcernContentRevision initial, ConcernContentRevision current) = FindingRowMapper.ToRevisions(row);
                return new FindingPublicationTarget(
                    row.RepositoryId,
                    initial,
                    current,
                    observed is null ? null : PullRequestRowMapper.ToPullRequest(observed).Identity)
                {
                    OwnerWorkspaceId = ReviewWriteScope.RepositoryOwner(db, row.RepositoryId)
                };
            },
            cancellationToken);
    }
}
