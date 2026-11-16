using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Owns SQL lifetime and atomicity of a Flag decision while the application chooses the verdict.
/// </summary>
/// <param name="unitOfWork">Runs each operation with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteFlagDecisionStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog) : IFlagDecisionStorageService
{
    private const string UncertainDecision = "The decision outcome is uncertain. Retry the same verdict to reconcile it.";

    /// <inheritdoc/>
    public Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        return unitOfWork.BeginWriteAsync<(FlagRow Row, Flag Flag), IFlagDecisionTransaction>(
            async session =>
            {
                // The catalog is read under the same failure policy as the Flag itself.
                string[] repositories = catalog.StoredRepositoryIds(workspaceId, cancellationToken);
                string id = flagId.Value;
                FlagRow row = await session.Flags.WithDecision()
                    .SingleOrDefaultAsync(flag => flag.FlagId == id && repositories.Contains(flag.RepositoryId), cancellationToken)
                    .ConfigureAwait(false)
                    ?? throw new FlagNotFoundException(id);
                return (row, FlagRowMapper.ToFlag(row));
            },
            (transaction, retained) => new DecisionTransaction(transaction, retained.Row, retained.Flag),
            cancellationToken);
    }

    private sealed class DecisionTransaction(ReviewsTransaction transaction, FlagRow row, Flag flag) : IFlagDecisionTransaction
    {
        public Flag Flag => flag;

        public Task CommitAsync(Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(decided);
            FlagDecision decision = decided.Decision ?? throw new ArgumentException("A decided Flag carries its decision.", nameof(decided));
            return transaction.CompleteAsync(
                async session =>
                {
                    if (finding is not null)
                    {
                        await session.Findings.AddAsync(finding, row.RepositoryId, row.PullRequestId, cancellationToken).ConfigureAwait(false);
                    }

                    row.State = StoredFlagState.Write(decided.State);
                    session.Db.FlagDecisions.Add(FlagRowMapper.ToDecisionRow(decision, row));
                },
                UncertainDecision,
                cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
