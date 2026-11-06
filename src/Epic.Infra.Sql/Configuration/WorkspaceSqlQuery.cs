using Epic.Domain.Labs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Infra.Sql.Findings;

/// <summary>
/// Reads workspace membership through the shared EF model.
/// </summary>
public static class WorkspaceSqlQuery
{
    /// <summary>
    /// Includes empty workspaces so membership does not determine workspace visibility.
    /// </summary>
    public static async Task<IReadOnlyList<WorkspaceCheckout>> ListAsync(string databasePath, Guid organizationId,
        CancellationToken cancellationToken = default)
    {
        await using var db = EpicDbContextFactory.Create(databasePath, SqliteOpenMode.ReadOnly);
        var organization = organizationId.ToString("D");
        var rows = await (from workspace in db.Set<WorkspaceRow>().AsNoTracking()
            where workspace.OrganizationId == organization
            join checkout in db.Set<WorkspaceRepositoryRow>() on workspace.WorkspaceId equals checkout.WorkspaceId into members
            from checkout in members.DefaultIfEmpty()
            join repository in db.Set<RepositoryRow>() on checkout.RepositoryId equals repository.RepositoryId into repositories
            from repository in repositories.DefaultIfEmpty()
            orderby workspace.Code, checkout.CheckoutNameKey
            select new { workspace.WorkspaceId, workspace.Code, workspace.Name,
                RepositoryId = checkout == null ? null : checkout.RepositoryId,
                CheckoutName = checkout == null ? null : checkout.CheckoutName,
                Origin = repository == null ? null : repository.Origin,
                CheckoutPath = checkout == null ? null : checkout.CheckoutPath }).ToListAsync(cancellationToken);
        return rows.Select(row => new WorkspaceCheckout(Guid.Parse(row.WorkspaceId), row.Code, row.Name,
            row.RepositoryId is null ? null : Guid.Parse(row.RepositoryId), row.CheckoutName,
            row.Origin is null ? null : Enum.Parse<RepositoryOrigin>(row.Origin), row.CheckoutPath)).ToArray();
    }
}

/// <summary>
/// Lists a checkout and its workspace, including a workspace with no members.
/// </summary>
public sealed record WorkspaceCheckout(Guid WorkspaceId, string Code, string Name, Guid? RepositoryId,
    string? CheckoutName, RepositoryOrigin? Origin, string? CheckoutPath = null);
