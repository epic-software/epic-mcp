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
public sealed class SqliteFindingPublicationTargetReader(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog)
    : IFindingPublicationTargetReader
{
    /// <inheritdoc />
    public Task<FindingPublicationTarget?> FindTargetAsync(Guid workspaceId, FindingId findingId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findingId);
        return unitOfWork.ReadAsync(
            async session =>
            {
                string[] repositories = catalog.ListStoredRepositoryIds(workspaceId, cancellationToken);
                FindingRow? row = await session.Findings
                    .FindWithRevisionsAsync(findingId.Value, repositories, cancellationToken)
                    .ConfigureAwait(false);
                if (row is null)
                {
                    return null;
                }

                PullRequestRow? observed = await session.PullRequests.FindLinkedAsync(row.PullRequestId, cancellationToken).ConfigureAwait(false);
                (ConcernContentRevision initial, ConcernContentRevision current) = FindingRowMapper.ToRevisions(row);
                return new FindingPublicationTarget(
                    StoredRepositoryId.Read(row.RepositoryId),
                    initial,
                    current,
                    observed is null ? null : PullRequestRowMapper.ToPullRequest(observed).Identity);
            },
            cancellationToken);
    }
}
