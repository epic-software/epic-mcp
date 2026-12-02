using Epic.Reviews;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Testing;

/// <summary>
/// Retains caller-built aggregates through the real storage ports, for states no use case can arrange.
/// </summary>
/// <remarks>
/// Examples are a Finding with notes, a Finding with a chosen identity and creation time, and a Flag whose
/// evidence carries a historical severity label. The rows are written by the production adapters, so a case
/// never depends on table or column names for its arrangement.
/// </remarks>
internal static class ReviewTestData
{
    /// <summary>
    /// Supplies stable reviewed source independently of any evidence excerpt.
    /// </summary>
    internal static readonly FlagSource Source = new("feature/retry", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207");

    /// <summary>
    /// Retains a Finding exactly as built, with a replay receipt under the given operation key.
    /// </summary>
    internal static async Task RetainFindingAsync(IFindingStorageService storage, DomainFinding finding, Guid repositoryId,
        string operationKey, CancellationToken cancellationToken)
    {
        await using IFindingRegistrationTransaction transaction =
            await storage.BeginRegistrationAsync(new OperationKey(operationKey), repositoryId, cancellationToken);
        await transaction.CommitAsync(finding, new byte[32], null, cancellationToken);
    }

    /// <summary>
    /// Retains a Raised Flag exactly as built and returns the display number storage assigned.
    /// </summary>
    internal static async Task<long> RetainFlagAsync(IFlagRegistrationStorageService storage, Flag raised, Guid repositoryId, CancellationToken cancellationToken)
    {
        await using IFlagWriteTransaction transaction = await storage.BeginAsync(raised.Id, cancellationToken);
        return await transaction.AddAsync(repositoryId, raised, cancellationToken);
    }

    /// <summary>
    /// Commits a verdict exactly as built, with the Finding an acceptance established.
    /// </summary>
    internal static async Task RetainDecisionAsync(IFlagDecisionStorageService storage, Guid workspaceId, Flag decided,
        DomainFinding? finding, CancellationToken cancellationToken)
    {
        if (!await storage.TryCommitAsync(workspaceId, decided, finding, cancellationToken))
        {
            throw new InvalidOperationException("The fixture Flag changed before its verdict.");
        }
    }

    /// <summary>
    /// Reads the aggregate the decision port loads for a retained Flag, without deciding anything.
    /// </summary>
    internal static Task<Flag> LoadFlagAsync(IFlagDecisionStorageService storage, Guid workspaceId, FlagId flagId, CancellationToken cancellationToken) =>
        storage.LoadAsync(workspaceId, flagId, cancellationToken);
    /// <summary>
    /// Checks historical artifact inventory without relying on the current pointer or EF domain mappings.
    /// </summary>
    internal static Task<StoredRevision[]> ReadRevisionsAsync(DbContext db, CancellationToken cancellationToken) =>
        db.Database.SqlQueryRaw<StoredRevision>("SELECT RevisionId, Title, ReportBytes FROM ContentRevisions ORDER BY RevisionId")
            .ToArrayAsync(cancellationToken);

    /// <summary>
    /// Exposes only the stored artifact facts needed by inventory assertions.
    /// </summary>
    internal sealed record StoredRevision(string RevisionId, string Title, byte[] ReportBytes);

}
