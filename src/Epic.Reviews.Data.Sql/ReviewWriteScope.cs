using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Verifies the Workspace relationship on the connection that admits a review write.
/// </summary>
internal static class ReviewWriteScope
{
    /// <summary>
    /// Rejects repository writes through a stale or cross-owner assignment.
    /// </summary>
    internal static void RequireRepository(ReviewsDbContext db, Guid workspaceId, Guid repositoryId)
    {
        if (!OwnsRepository(db, workspaceId, repositoryId))
        {
            throw new ReviewConflictException("The repository is no longer assigned to its owning workspace.");
        }
    }

    /// <summary>
    /// Reads the authoritative owner assignment from the transaction that will admit the write.
    /// </summary>
    internal static bool OwnsRepository(ReviewsDbContext db, Guid workspaceId, Guid repositoryId) =>
        db.Database.SqlQuery<int>($"""
            SELECT 1 AS Value FROM Repositories r JOIN WorkspaceRepositories a
                ON a.RepositoryId = r.RepositoryId AND a.OrganizationId = r.OrganizationId
            WHERE r.RepositoryId = {repositoryId.ToString("D")} AND r.OwnerWorkspaceId = {workspaceId.ToString("D")}
                AND a.WorkspaceId = r.OwnerWorkspaceId
            """).Any();

    /// <summary>
    /// Verifies the scope and evidence again before claiming an external publication.
    /// </summary>
    internal static void RequireFinding(ReviewsDbContext db, Guid workspaceId, string findingId, string revisionId,
        CancellationToken cancellationToken)
    {
        FindingRow finding = db.FindingStore.Find(findingId, repositories: null, cancellationToken)
            ?? throw new ReviewNotFoundException("The Finding is unavailable in this workspace.");
        RequireRepository(db, workspaceId, finding.RepositoryId);
        if (!string.Equals(revisionId, finding.InitialRevisionId, StringComparison.Ordinal)
            && !string.Equals(revisionId, finding.CurrentRevisionId, StringComparison.Ordinal))
        {
            throw new ReviewConflictException("The selected Finding revision is no longer available. Refresh the Finding.");
        }
    }
}
