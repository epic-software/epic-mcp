using Epic.Reviews.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Loads Flags with what their aggregate needs and moves the pointer to their evidence.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class FlagStore(ReviewsDbContext db)
{
    /// <summary>
    /// Queries Flags together with their evidence revision.
    /// </summary>
    /// <returns>A composable query whose rows can be mapped to evidence.</returns>
    internal IQueryable<FlagRow> WithRevision() => db.Flags.Include(flag => flag.Revision);

    /// <summary>
    /// Queries Flags together with their evidence revision and their verdict.
    /// </summary>
    /// <returns>A composable query whose rows can be mapped to aggregates.</returns>
    internal IQueryable<FlagRow> WithDecision() => WithRevision().Include(flag => flag.Decision);

    /// <summary>
    /// Reads the number the database assigned to a retained Flag.
    /// </summary>
    /// <param name="flagId">The identity of a retained Flag.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The display number.</returns>
    internal Task<long> DisplayNumberAsync(string flagId, CancellationToken cancellationToken) => db.FlagDisplayNumbers
        .Where(display => display.FlagId == flagId)
        .Select(display => display.Number)
        .SingleAsync(cancellationToken);

    /// <summary>
    /// Moves a Raised Flag from the revision this operation loaded to another retained revision.
    /// </summary>
    /// <param name="flag">The row as this operation loaded it.</param>
    /// <param name="nextRevisionId">The identity of a revision that is already saved in the same repository.</param>
    /// <param name="cancellationToken">Cancels the update.</param>
    /// <returns>Completion after the pointer moved. The statement runs at once, inside the open transaction.</returns>
    /// <exception cref="ReviewConflictException">The Flag is no longer Raised, or no longer points at the loaded revision.</exception>
    /// <remarks>
    /// The pointer is part of a key that decisions reference, and the change tracker does not update key
    /// properties. A guarded set-based update moves it and proves in the same statement that nothing changed.
    /// </remarks>
    internal async Task MoveRevisionAsync(FlagRow flag, string nextRevisionId, CancellationToken cancellationToken)
    {
        int moved = await db.Flags
            .Where(candidate => candidate.FlagId == flag.FlagId
                && candidate.RepositoryId == flag.RepositoryId
                && candidate.RevisionId == flag.RevisionId
                && candidate.State == StoredFlagState.Raised)
            .ExecuteUpdateAsync(update => update.SetProperty(candidate => candidate.RevisionId, nextRevisionId), cancellationToken)
            .ConfigureAwait(false);
        if (moved != 1)
        {
            throw new ReviewConflictException("Flag evidence no longer matches the selected revision.");
        }
    }
}
