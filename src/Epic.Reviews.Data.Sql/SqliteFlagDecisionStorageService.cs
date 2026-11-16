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
public sealed class SqliteFlagDecisionStorageService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog) : IFlagDecisionStorageService
{
    private const string UncertainDecision = "The decision outcome is uncertain. Retry the same verdict to reconcile it.";

    /// <inheritdoc/>
    public async Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            LoadedFlag loaded = await transaction
                .ReadAsync(async session =>
                {
                    // The catalog is read under the same failure policy as the Flag itself.
                    string[] repositories = catalog.ListStoredRepositoryIds(workspaceId, cancellationToken);
                    FlagRow row = await session.Flags.FindAsync(flagId.Value, repositories, cancellationToken).ConfigureAwait(false)
                        ?? throw new FlagNotFoundException(flagId.Value);
                    return new LoadedFlag(row, FlagRowMapper.ToFlag(row));
                })
                .ConfigureAwait(false);
            return new DecisionTransaction(transaction, loaded.Row, loaded.Flag);
        }
        catch
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // The row of the Flag together with the aggregate that was rebuilt from it.
    private sealed record LoadedFlag(FlagRow Row, Flag Flag);

    private sealed class DecisionTransaction(ReviewsWriteTransaction transaction, FlagRow row, Flag flag) : IFlagDecisionTransaction
    {
        /// <inheritdoc/>
        public Flag Flag => flag;

        /// <inheritdoc/>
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

                    session.Flags.AddDecision(row, decided.State, decision);
                },
                UncertainDecision,
                cancellationToken);
        }

        /// <inheritdoc/>
        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
