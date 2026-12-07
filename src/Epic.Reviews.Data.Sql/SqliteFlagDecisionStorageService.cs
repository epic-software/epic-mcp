using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Owns SQL lifetime and atomicity of a Flag decision while the application chooses the verdict.
/// </summary>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteFlagDecisionStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceRepositoryAssignments catalog) : IFlagDecisionStorageService
{
    private const string UncertainDecision = "The decision outcome is uncertain. Retry the same verdict to reconcile it.";

    /// <inheritdoc/>
    public Task<Flag> LoadAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        return unitOfWork.ReadAsync(db =>
        {
            Guid[] repositories = catalog.ListRepositoryIds(workspaceId, cancellationToken);
            FlagRow row = db.FlagStore.Find(flagId.Value, repositories, cancellationToken)
                ?? throw new FlagNotFoundException(flagId.Value);
            return FlagRowMapper.ToFlag(row);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<bool> TryCommitAsync(Guid workspaceId, Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decided);
        FlagDecision decision = decided.Decision ?? throw new ArgumentException("A decided Flag carries its decision.", nameof(decided));
        // The application has already chosen the verdict. Only validation and persistence hold the writer lock.
        return unitOfWork.WriteAsync<bool>(db =>
        {
            Guid[] repositories = catalog.ListRepositoryIds(workspaceId, cancellationToken);
            FlagRow row = db.FlagStore.Find(decided.Id.Value, repositories, cancellationToken)
                ?? throw new FlagNotFoundException(decided.Id.Value);
            if (row.Decision is not null || row.RevisionId != decided.DraftContentRevisionId.RevisionId.Value)
            {
                return new(false, HasWrite: false);
            }

            if (finding is not null)
            {
                db.FindingStore.Add(finding, row.RepositoryId, row.PullRequestId, cancellationToken);
            }

            db.FlagStore.AddDecision(row, decided.State, decision);
            return new(true, HasWrite: true);
        }, UncertainDecision, cancellationToken);
    }
}
