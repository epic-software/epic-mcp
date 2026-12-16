using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Verifies the Workspace relationship on the connection that admits a review write.
/// </summary>
internal static class ReviewWriteScope
{
    /// <summary>
    /// Uses the durable assignment only when it is also the configured scope authority.
    /// </summary>
    internal static bool RequiresCatalogAssignment(IWorkspaceRepositoryAssignments? assignments) =>
        assignments is null or ReviewsWorkspaceAssignments { UsesCatalogAssignments: true };

    /// <summary>
    /// Reads the repository's durable workspace owner even when a separate assignment grants access.
    /// </summary>
    internal static Guid RepositoryOwner(ReviewsDbContext db, Guid repositoryId)
    {
        string? stored = db.Database.SqlQuery<string>($"""
            SELECT OwnerWorkspaceId AS Value FROM Repositories WHERE RepositoryId = {repositoryId.ToString("D")}
            """).SingleOrDefault();
        return Guid.TryParse(stored, out Guid owner) && owner != Guid.Empty
            ? owner
            : throw new ReviewConflictException("The repository no longer has a retained workspace owner.");
    }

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
    internal static void RequireFinding(ReviewsDbContext db, Guid? assignedWorkspace, string findingId, string revisionId,
        CancellationToken cancellationToken, Guid? expectedOwner = null)
    {
        FindingRow finding = db.FindingStore.Find(findingId, repositories: null, cancellationToken)
            ?? throw new ReviewNotFoundException("The Finding is unavailable in this workspace.");
        if (assignedWorkspace is { } workspaceId)
        {
            RequireRepository(db, workspaceId, finding.RepositoryId);
        }

        if (expectedOwner is { } owner && RepositoryOwner(db, finding.RepositoryId) != owner)
        {
            throw new ReviewConflictException("The Finding's repository owner changed. Refresh the Finding.");
        }

        if (!string.Equals(revisionId, finding.InitialRevisionId, StringComparison.Ordinal)
            && !string.Equals(revisionId, finding.CurrentRevisionId, StringComparison.Ordinal))
        {
            throw new ReviewConflictException("The selected Finding revision is no longer available. Refresh the Finding.");
        }
    }
}
