using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Loads Flags with what their aggregate needs and stages new, revised and decided ones.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="revisions">Admits the evidence of a new or revised Flag.</param>
internal sealed class FlagStore(ReviewsDbContext db, RevisionStore revisions)
{
    /// <summary>
    /// Finds one Flag with its evidence revision and, when it has one, its verdict.
    /// </summary>
    /// <param name="flagId">The Flag identity.</param>
    /// <param name="repositories">The stored identities of the repositories in scope, or null for every repository.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>A row that can be mapped to the aggregate, or null when no Flag in scope has this identity.</returns>
    internal FlagRow? Find(string flagId, Guid[]? repositories, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IQueryable<FlagRow> flags = db.Flags.Include(flag => flag.Revision).Include(flag => flag.Decision);
        if (repositories is not null)
        {
            flags = flags.Where(flag => repositories.Contains(flag.RepositoryId));
        }

        return flags.SingleOrDefault(flag => flag.FlagId == flagId);
    }

    /// <summary>
    /// Finds the number the database assigned to a retained Flag.
    /// </summary>
    /// <param name="flagId">The identity of a retained Flag.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The display number.</returns>
    internal long FindDisplayNumber(string flagId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return db.FlagDisplayNumbers
            .Where(display => display.FlagId == flagId)
            .Select(display => display.Number)
            .Single();
    }

    /// <summary>
    /// Stages a new Flag with its evidence and the request for a display number.
    /// </summary>
    /// <param name="flag">The Raised aggregate to retain.</param>
    /// <param name="repositoryId">The stored identity of the catalog repository the Flag is raised in.</param>
    /// <param name="cancellationToken">Cancels the revision lookup.</param>
    /// <returns>The display number row. The database fills in its number when the operation is saved.</returns>
    /// <exception cref="ReviewConflictException">The revision identity already belongs to different evidence.</exception>
    internal FlagDisplayNumberRow Add(Flag flag, Guid repositoryId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        revisions.Admit(repositoryId, flag.DraftContentRevision, cancellationToken);
        db.Flags.Add(FlagRowMapper.ToRow(flag, repositoryId));
        var display = new FlagDisplayNumberRow { FlagId = flag.Id.Value };
        db.FlagDisplayNumbers.Add(display);
        return display;
    }

    /// <summary>
    /// Stages the verdict of a Flag and its new state.
    /// </summary>
    /// <param name="flag">The tracked row of the Flag.</param>
    /// <param name="state">The state the verdict leaves the Flag in.</param>
    /// <param name="decision">The verdict.</param>
    internal void AddDecision(FlagRow flag, FlagState state, FlagDecision decision)
    {
        flag.State = StoredFlagState.Write(state);
        db.FlagDecisions.Add(FlagRowMapper.ToDecisionRow(decision, flag));
    }

    /// <summary>
    /// Replaces the evidence of a Raised Flag with another revision.
    /// </summary>
    /// <param name="flag">The row as this operation loaded it.</param>
    /// <param name="revised">The replacement state of the aggregate, with its new evidence.</param>
    /// <param name="cancellationToken">Cancels the lookup, the save and the update.</param>
    /// <returns>Completion after the pointer moved. Both statements run at once, inside the open transaction.</returns>
    /// <exception cref="ReviewConflictException">
    /// The revision identity already belongs to different evidence, or the Flag is no longer Raised, or it no
    /// longer points at the revision this operation loaded.
    /// </exception>
    /// <remarks>
    /// The pointer is part of a key that decisions reference, and the change tracker does not update key
    /// properties. So the new revision is saved first, because the pointer can only reference a saved row, and
    /// a guarded set-based update then moves the pointer and proves in the same statement that nothing changed.
    /// </remarks>
    internal void ReplaceRevision(FlagRow flag, Flag revised, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        revisions.Admit(flag.RepositoryId, revised.DraftContentRevision, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
        string nextRevisionId = revised.DraftContentRevisionId.RevisionId.Value;
        int moved = db.Flags
            .Where(candidate => candidate.FlagId == flag.FlagId
                && candidate.RepositoryId == flag.RepositoryId
                && candidate.RevisionId == flag.RevisionId
                && candidate.State == StoredFlagState.Raised)
            .ExecuteUpdate(update => update.SetProperty(candidate => candidate.RevisionId, nextRevisionId));
        if (moved != 1)
        {
            throw new ReviewConflictException("Flag evidence no longer matches the selected revision.");
        }
    }
}
