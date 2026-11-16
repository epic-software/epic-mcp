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
    public async Task<IFlagDecisionTransaction> BeginAsync(Guid workspaceId, FlagId flagId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(flagId);
        ReviewsWriteTransaction transaction = await unitOfWork.BeginWriteAsync(cancellationToken);
        try
        {
            string id = flagId.Value;
            FlagRow row = await transaction.ReadAsync(session =>
            {
                // The catalog is read under the same failure policy as the Flag itself.
                string[] repositories = catalog.ListRepositories(workspaceId, cancellationToken: cancellationToken)
                    .Select(checkout => checkout.RepositoryId.ToString("D")).ToArray();
                return session.Db.Set<FlagRow>()
                    .Include(flag => flag.Revision)
                    .Include(flag => flag.Decision)
                    .SingleOrDefaultAsync(flag => flag.FlagId == id && repositories.Contains(flag.RepositoryId), cancellationToken);
            }) ?? throw new FlagNotFoundException(id);
            Flag retained = await transaction.ReadAsync(_ => Task.FromResult(ReviewRowMapper.ToFlag(row)));
            return new DecisionTransaction(transaction, row, retained);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private sealed class DecisionTransaction(ReviewsWriteTransaction transaction, FlagRow row, Flag flag) : IFlagDecisionTransaction
    {
        public Flag Flag => flag;

        public Task CommitAsync(Flag decided, DomainFinding? finding, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(decided);
            FlagDecision decision = decided.Decision ?? throw new ArgumentException("A decided Flag carries its decision.", nameof(decided));
            return transaction.CompleteAsync(async session =>
            {
                if (finding is not null)
                {
                    await session.Findings.AddAsync(finding, row.RepositoryId, row.PullRequestId, cancellationToken);
                }

                row.State = decided.State.ToString();
                session.Db.Add(ReviewRowMapper.ToRow(decision, row));
            }, UncertainDecision, cancellationToken);
        }

        public ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
