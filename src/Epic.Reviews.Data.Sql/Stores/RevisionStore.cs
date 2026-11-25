using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Admits immutable evidence revisions into one catalog repository.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class RevisionStore(ReviewsDbContext db)
{
    /// <summary>
    /// Stages a revision, or returns the stored row when the same evidence is already retained under that identity.
    /// </summary>
    /// <param name="repositoryId">The stored identity of the catalog repository that owns the revision.</param>
    /// <param name="revision">The evidence to admit.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    /// <returns>The stored or newly staged row. Nothing is saved.</returns>
    /// <exception cref="ReviewConflictException">The revision identity already belongs to different evidence.</exception>
    /// <exception cref="InvalidDataException">The stored row under that identity is damaged.</exception>
    /// <remarks>
    /// The lookup and the staged row are atomic only under the writer lock. An optimistic save calls
    /// this without the lock, and reports a lost race as a conflict when it saves.
    /// </remarks>
    internal async Task<ContentRevisionRow> AdmitAsync(string repositoryId, ConcernContentRevision revision, CancellationToken cancellationToken)
    {
        string revisionId = revision.Reference.RevisionId.Value;
        // Find answers from the rows this operation already staged before it asks the database.
        ContentRevisionRow? retained = await db.ContentRevisions.FindAsync([repositoryId, revisionId], cancellationToken).ConfigureAwait(false);
        if (retained is not null)
        {
            return RevisionRowMapper.ToRevision(retained).HasSameContent(revision)
                ? retained
                : throw new ReviewConflictException("Revision identity already belongs to different evidence.");
        }

        ContentRevisionRow row = RevisionRowMapper.ToRow(repositoryId, revision);
        db.ContentRevisions.Add(row);
        return row;
    }
}
