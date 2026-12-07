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
        return unitOfWork.ReadAsync(async db =>
        {
            string[] repositories = catalog.ListStoredRepositoryIds(workspaceId, cancellationToken);
            FlagRow row = await db.FlagStore.FindAsync(flagId.Value, repositories, cancellationToken).ConfigureAwait(false)
                ?? throw new FlagNotFoundException(flagId.Value);
            return FlagRowMapper.ToFlag(row);
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public async Task<bool> TryCommitAsync(Guid workspaceId, Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(decided);
        FlagDecision decision = decided.Decision ?? throw new ArgumentException("A decided Flag carries its decision.", nameof(decided));
        // The application has already chosen the verdict. Only validation and persistence hold the writer lock.
        await using ReviewsDbContext db = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string[] repositories = catalog.ListStoredRepositoryIds(workspaceId, cancellationToken);
            FlagRow row = await db.FlagStore.FindAsync(decided.Id.Value, repositories, cancellationToken).ConfigureAwait(false)
                ?? throw new FlagNotFoundException(decided.Id.Value);
            if (row.Decision is not null || row.RevisionId != decided.DraftContentRevisionId.RevisionId.Value)
            {
                return false;
            }

            if (finding is not null)
            {
                await db.FindingStore.AddAsync(finding, row.RepositoryId, row.PullRequestId, cancellationToken).ConfigureAwait(false);
            }

            db.FlagStore.AddDecision(row, decided.State, decision);
            await ReviewsUnitOfWork.SaveAndCommitAsync(db, UncertainDecision, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception error) when (ReviewStorageFailures.Translate(error) is { } translated)
        {
            throw translated;
        }
    }
}
