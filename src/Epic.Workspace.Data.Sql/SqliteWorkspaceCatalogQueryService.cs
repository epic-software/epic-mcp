using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Publishes Workspace-owned catalog facts through operation-owned read-only contexts.
/// </summary>
/// <param name="databasePath">The existing Workspace database file.</param>
/// <param name="access">The operator's workspace limit. Null permits every workspace.</param>
/// <remarks>
/// Every member hides workspaces outside <paramref name="access"/>, and the repositories that belong
/// only to them, as if they were not registered.
/// </remarks>
public sealed class SqliteWorkspaceCatalogQueryService(string databasePath, WorkspaceAccess? access = null) : IWorkspaceCatalogQueryService
{
    private readonly WorkspaceAccess _access = access ?? WorkspaceAccess.Unrestricted;
    private readonly string[]? _visible = access?.Workspaces?.Select(id => id.ToString("D")).ToArray();

    /// <inheritdoc/>
    public WorkspaceAccess Access => _access;

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        Execute(db =>
        {
            IQueryable<WorkspaceRow> query = db.Set<WorkspaceRow>().AsNoTracking();
            if (_visible is { } visible)
            {
                query = query.Where(row => visible.Contains(row.WorkspaceId));
            }
            if (organizationId is { } organization)
            {
                var id = organization.ToString("D");
                query = query.Where(row => row.OrganizationId == id);
            }
            return Read(query.OrderBy(row => row.Name).ThenBy(row => row.WorkspaceId)
                .Select(row => new WorkspaceSummary(Guid.Parse(row.WorkspaceId), Guid.Parse(row.OrganizationId), row.Code, row.Name)), cancellationToken);
        }, cancellationToken);

    /// <inheritdoc/>
    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) =>
        Execute(db =>
        {
            if (!_access.Allows(workspaceId))
            {
                return null;
            }
            var id = workspaceId.ToString("D");
            return Read(db.Set<WorkspaceRow>().AsNoTracking().Where(row => row.WorkspaceId == id)
                .Select(row => new WorkspaceSummary(Guid.Parse(row.WorkspaceId), Guid.Parse(row.OrganizationId), row.Code, row.Name)), cancellationToken).SingleOrDefault();
        }, cancellationToken);

    /// <inheritdoc/>
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
        CancellationToken cancellationToken = default) => Execute(db =>
    {
        if (!_access.Allows(workspaceId))
        {
            return Array.Empty<RepositoryCheckout>();
        }
        var id = workspaceId.ToString("D");
        IQueryable<WorkspaceRow> workspaces = db.Set<WorkspaceRow>().AsNoTracking().Where(row => row.WorkspaceId == id);
        if (organizationId is { } organization)
        {
            var scope = organization.ToString("D");
            workspaces = workspaces.Where(row => row.OrganizationId == scope);
        }
        IQueryable<RepositoryCheckout> query = from checkout in db.Set<WorkspaceRepositoryRow>().AsNoTracking()
                                               join workspace in workspaces
                                                   on new { checkout.WorkspaceId, checkout.OrganizationId } equals new { workspace.WorkspaceId, workspace.OrganizationId }
                                               join repository in db.Set<RepositoryRow>().AsNoTracking()
                                                   on new { checkout.RepositoryId, checkout.OrganizationId } equals new { repository.RepositoryId, repository.OrganizationId }
                                               orderby checkout.CheckoutName, checkout.RepositoryId
                                               select new RepositoryCheckout(Guid.Parse(workspace.WorkspaceId), workspace.Name, Guid.Parse(repository.RepositoryId),
                                                   checkout.CheckoutName, repository.ShortName, LocalPath(checkout.CheckoutPath));
        return Read(query, cancellationToken);
    }, cancellationToken);

    /// <summary>
    /// Publishes a stored checkout path only when it does not name a remote or device location.
    /// </summary>
    /// <param name="path">The path exactly as the database holds it.</param>
    /// <returns>The path, or null when it is absent or is a UNC, WebDAV or device path.</returns>
    /// <remarks>
    /// Consumers run Git in this path. The database file is not trusted to choose a remote location,
    /// so a stored path is judged again here even though registration admitted it.
    /// </remarks>
    private static string? LocalPath(string? path) => CheckoutLocation.IsLocal(path) ? path : null;

    /// <inheritdoc/>
    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => Execute(db =>
    {
        var id = repositoryId.ToString("D");
        // A limited host knows a repository only through a checkout in one of its workspaces.
        if (_visible is { } visible && !db.Set<WorkspaceRepositoryRow>().AsNoTracking()
                .Any(row => row.RepositoryId == id && visible.Contains(row.WorkspaceId)))
        {
            return null;
        }
        var query = from repository in db.Set<RepositoryRow>().AsNoTracking()
                    where repository.RepositoryId == id
                    join remote in db.Set<RepositoryRemoteRow>().AsNoTracking().Where(row => row.ConnectionId != null)
                        on repository.RepositoryId equals remote.RepositoryId into remotes
                    from remote in remotes.DefaultIfEmpty()
                    orderby remote.Ordinal
                    select new { remote.ConnectionId, remote.RepositoryLocator, remote.ProviderIdentity };
        var rows = Read(query, cancellationToken);
        return rows.Length == 0 ? null : new RepositoryRegistration(repositoryId, rows.Where(row => row.ConnectionId is not null)
            .Select(row => new HostedRepository(Guid.Parse(row.ConnectionId!), row.RepositoryLocator!,
                row.ProviderIdentity is null ? null : new ProviderRepositoryDto(row.ProviderIdentity.Provider, row.ProviderIdentity.Organization, row.ProviderIdentity.NativeRepositoryId))).ToArray());
    }, cancellationToken);

    private T Execute<T>(Func<WorkspaceDbContext, T> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var db = WorkspaceDbContext.Create(databasePath, SqliteOpenMode.ReadOnly);
        T result = read(db);
        token.ThrowIfCancellationRequested();
        return result;
    }

    private static T[] Read<T>(IQueryable<T> query, CancellationToken token)
    {
        var rows = new List<T>();
        token.ThrowIfCancellationRequested();
        using IEnumerator<T> reader = query.AsEnumerable().GetEnumerator();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!reader.MoveNext())
            {
                break;
            }

            rows.Add(reader.Current);
        }
        token.ThrowIfCancellationRequested();
        return rows.ToArray();
    }
}
