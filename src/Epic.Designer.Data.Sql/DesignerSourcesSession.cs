using Epic.Designer.Data.Sql.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Serves the sources port inside one operation context.
/// </summary>
internal sealed class DesignerSourcesSession(DesignerDbContext db) : IDesignerSourceWriter
{
    /// <inheritdoc />
    public GitRepositorySource[] Sources(Guid workspaceId, Guid[]? ids = null)
    {
        IQueryable<GitSourceRow> rows = db.Set<GitSourceRow>().Where(row => row.WorkspaceId == workspaceId);
        if (ids is not null)
        {
            rows = rows.Where(row => ids.Contains(row.Id));
        }

        return rows.OrderBy(row => row.Provider).ThenBy(row => row.RepositoryName).ToArray().Select(DesignerRows.ToSource).ToArray();
    }

    /// <inheritdoc />
    public GitRepositorySource? FindSource(Guid workspaceId, Guid connectionId, string provider, string nativeRepositoryId) =>
        db.Set<GitSourceRow>().SingleOrDefault(row => row.WorkspaceId == workspaceId && row.ProviderConnectionId == connectionId
            && row.Provider == provider && row.NativeRepositoryId == nativeRepositoryId) is { } row ? DesignerRows.ToSource(row) : null;

    /// <inheritdoc />
    public GitRepositorySource? Source(Guid workspaceId, Guid id) =>
        db.Set<GitSourceRow>().SingleOrDefault(row => row.WorkspaceId == workspaceId && row.Id == id) is { } row ? DesignerRows.ToSource(row) : null;

    /// <inheritdoc />
    public void Save(GitRepositorySource value)
    {
        DesignerProviderMembership.Require(db, value.WorkspaceId, value.ProviderConnectionId);
        DesignerRows.Put(db, new GitSourceRow
        {
            Id = value.Id,
            WorkspaceId = value.WorkspaceId,
            ProviderConnectionId = value.ProviderConnectionId,
            Provider = value.Provider,
            ProviderOrganization = value.ProviderOrganization,
            NativeRepositoryId = value.NativeRepositoryId,
            RepositoryLocator = value.RepositoryLocator,
            RepositoryName = value.RepositoryName
        }, value.Id);
    }

    /// <inheritdoc />
    public GitSourceBaseline? LatestScan(Guid workspaceId, Guid sourceId, string refName) =>
        (from update in db.Set<UpdateRow>()
         join baseline in db.Set<BaselineRow>() on update.Id equals baseline.ImplementationUpdateId
         where update.WorkspaceId == workspaceId && update.GitRepositorySourceId == sourceId && update.RefName == refName
         orderby baseline.ScannedAtUtc descending, update.RequestId descending
         select new GitSourceBaseline(baseline.GitRepositorySourceId, update.RefName, baseline.ScannedHeadCommit, baseline.ScannedAtUtc))
        .FirstOrDefault();
}
