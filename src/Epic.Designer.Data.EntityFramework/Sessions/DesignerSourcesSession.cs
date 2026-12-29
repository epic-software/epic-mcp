using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the sources port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerSourcesSession(DbContext db) : IDesignerSourceWriter
{
    /// <inheritdoc />
    public async Task<GitRepositorySource[]> SourcesAsync(Guid workspaceId, Guid[]? ids, CancellationToken cancellationToken)
    {
        IQueryable<GitSourceRow> rows = db.Set<GitSourceRow>().Where(row => row.WorkspaceId == workspaceId);
        if (ids is not null)
        {
            rows = rows.Where(row => ids.Contains(row.Id));
        }

        GitSourceRow[] ordered = await rows.OrderBy(row => row.Provider).ThenBy(row => row.RepositoryName).ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return ordered.Select(DesignerRows.ToSource).ToArray();
    }

    /// <inheritdoc />
    public async Task<GitRepositorySource[]> SourcePageAsync(Guid workspaceId, int skip, int count, CancellationToken cancellationToken)
    {
        GitSourceRow[] page = await db.Set<GitSourceRow>().Where(row => row.WorkspaceId == workspaceId).OrderBy(row => row.Provider)
            .ThenBy(row => row.RepositoryName).ThenBy(row => row.Id).Skip(skip).Take(count).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return page.Select(DesignerRows.ToSource).ToArray();
    }

    /// <inheritdoc />
    public async Task<GitRepositorySource?> FindSourceAsync(Guid workspaceId, Guid connectionId, string provider, string nativeRepositoryId,
        CancellationToken cancellationToken) =>
        await db.Set<GitSourceRow>().SingleOrDefaultAsync(row => row.WorkspaceId == workspaceId && row.ProviderConnectionId == connectionId
            && row.Provider == provider && row.NativeRepositoryId == nativeRepositoryId, cancellationToken).ConfigureAwait(false) is { } row
            ? DesignerRows.ToSource(row) : null;

    /// <inheritdoc />
    public async Task<GitRepositorySource?> SourceAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken) =>
        await db.Set<GitSourceRow>().SingleOrDefaultAsync(row => row.WorkspaceId == workspaceId && row.Id == id, cancellationToken)
            .ConfigureAwait(false) is { } row ? DesignerRows.ToSource(row) : null;

    /// <inheritdoc />
    public Task SaveAsync(GitRepositorySource value, CancellationToken cancellationToken) => DesignerRows.PutAsync(db, new GitSourceRow
    {
        Id = value.Id,
        WorkspaceId = value.WorkspaceId,
        ProviderConnectionId = value.ProviderConnectionId,
        Provider = value.Provider,
        ProviderOrganization = value.ProviderOrganization,
        NativeRepositoryId = value.NativeRepositoryId,
        RepositoryLocator = value.RepositoryLocator,
        RepositoryName = value.RepositoryName,
        ServiceUrl = value.ServiceUrl,
        RecordedAtUtc = value.RecordedAtUtc,
        RecordedBy = value.RecordedBy
    }, [value.Id], cancellationToken);

    /// <inheritdoc />
    public Task<GitSourceBaseline?> LatestScanAsync(Guid workspaceId, Guid sourceId, string refName, CancellationToken cancellationToken) =>
        (from update in db.Set<UpdateRow>()
         join baseline in db.Set<BaselineRow>() on update.Id equals baseline.ImplementationUpdateId
         where update.WorkspaceId == workspaceId && update.GitRepositorySourceId == sourceId && update.RefName == refName
         orderby update.RecordedAtUtc descending, update.Sequence descending, update.RequestId descending
         select new GitSourceBaseline(baseline.GitRepositorySourceId, update.RefName, baseline.ScannedHeadCommit, baseline.ScannedAtUtc))
        .FirstOrDefaultAsync(cancellationToken);
}
