using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Persists local registrations in the checkout catalog used by Workspace Review.
/// </summary>
/// <param name="databasePath">The shared SQLite database file path.</param>
/// <param name="access">The operator's workspace limit applied to every read and registration.</param>
/// <remarks>
/// Opens an EF context per operation. Registration retains Local provenance and excludes remote and
/// branch inventories. The caller admits existing checkout paths; this adapter does not validate
/// filesystem contents, clone repositories or apply migrations. Workspaces outside
/// <paramref name="access"/> are not listed, resolve no checkout path and cannot be registered.
/// </remarks>
internal sealed class SqliteWorkspaceRegistrationStorageService(string databasePath, WorkspaceAccess access) : IWorkspaceRegistrationStorageService
{
    private readonly string[]? _visible = access.Workspaces?.Select(id => id.ToString("D")).ToArray();

    /// <summary>
    /// Includes empty workspaces and the repository identities needed to register evidence.
    /// </summary>
    /// <param name="organizationId">The organization whose registered workspaces are requested.</param>
    /// <returns>Workspaces ordered by name and identity, with repositories ordered by their normalized checkout name.</returns>
    public RegisteredWorkspace[] List(Guid organizationId)
    {
        using var db = WorkspaceDbContext.Create(databasePath, SqliteOpenMode.ReadOnly);
        var organization = organizationId.ToString("D");
        IQueryable<WorkspaceRow> workspaces = db.Set<WorkspaceRow>().AsNoTracking().Where(row => row.OrganizationId == organization);
        if (_visible is { } visible)
        {
            workspaces = workspaces.Where(row => visible.Contains(row.WorkspaceId));
        }
        var query = from workspace in workspaces
                    join checkout in db.Set<WorkspaceRepositoryRow>().AsNoTracking()
                        on new { workspace.WorkspaceId, workspace.OrganizationId } equals new { checkout.WorkspaceId, checkout.OrganizationId } into checkouts
                    from checkout in checkouts.DefaultIfEmpty()
                    join repository in db.Set<RepositoryRow>().AsNoTracking()
                        on new { checkout.RepositoryId, checkout.OrganizationId } equals new { repository.RepositoryId, repository.OrganizationId } into repositories
                    from repository in repositories.DefaultIfEmpty()
                    orderby workspace.Name, workspace.WorkspaceId, checkout.CheckoutNameKey
                    select new
                    {
                        workspace.WorkspaceId,
                        workspace.Code,
                        workspace.Name,
                        RepositoryId = checkout.RepositoryId,
                        checkout.CheckoutName,
                        ShortName = repository.ShortName ?? checkout.CheckoutName
                    };
        return query.ToArray().GroupBy(row => (row.WorkspaceId, row.Code, row.Name)).Select(group =>
            new RegisteredWorkspace(Guid.Parse(group.Key.WorkspaceId), group.Key.Code, group.Key.Name,
                group.Where(row => row.RepositoryId is not null).Select(row =>
                    new RegisteredRepository(Guid.Parse(row.RepositoryId), row.CheckoutName, row.ShortName)).ToArray())).ToArray();
    }

    /// <summary>
    /// Resolves one registered checkout without exposing paths outside the installation and workspace.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="workspaceId">The required workspace membership.</param>
    /// <param name="repositoryId">The registered repository identity.</param>
    /// <returns>The retained path, or null when membership or a path is absent or the path names a remote or device location.</returns>
    /// <remarks>
    /// The caller runs Git in the returned path. A stored path is judged again here, without touching
    /// the filesystem, so a database file cannot direct Git to a UNC, WebDAV or device location.
    /// </remarks>
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId)
    {
        if (!access.Allows(workspaceId))
        {
            return null;
        }
        using var db = WorkspaceDbContext.Create(databasePath, SqliteOpenMode.ReadOnly);
        var organization = organizationId.ToString("D");
        var workspaceKey = workspaceId.ToString("D");
        var repositoryKey = repositoryId.ToString("D");
        string? path = (from checkout in db.Set<WorkspaceRepositoryRow>().AsNoTracking()
                        join workspace in db.Set<WorkspaceRow>().AsNoTracking()
                            on new { checkout.WorkspaceId, checkout.OrganizationId } equals new { workspace.WorkspaceId, workspace.OrganizationId }
                        where checkout.WorkspaceId == workspaceKey && checkout.OrganizationId == organization && checkout.RepositoryId == repositoryKey
                        select checkout.CheckoutPath).SingleOrDefault();
        return CheckoutLocation.IsLocal(path) ? path : null;
    }

    /// <summary>
    /// Commits the aggregate and its checkouts together and recognizes an identical retry.
    /// </summary>
    /// <param name="workspace">The admitted workspace with its repository assignments.</param>
    /// <param name="checkouts">Paths and optional labels keyed by every assigned repository identity.</param>
    /// <param name="cancellationToken">Cancels before admission, between repository staging and before commit.</param>
    /// <returns>True for a commit or matching replay; false when the workspace identity has different retained registration data.</returns>
    /// <exception cref="WorkspaceSetupException">The host is limited to workspaces that do not include this one.</exception>
    /// <remarks>
    /// Replay compares organization, code, name and the set of path, checkout-name and short-name
    /// triples. String equality is ordinal. Candidate repository GUIDs do not participate in replay
    /// matching. An immediate writer transaction serializes replay checks with tracked inserts.
    /// Retrieve the retained catalog after success to obtain authoritative identities.
    /// </remarks>
    public bool TryRegister(Epic.Workspace.Domain.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.Allows(workspace.Id))
        {
            throw new WorkspaceSetupException("This Epic host is limited to selected workspaces and cannot register another one.");
        }
        using var db = WorkspaceDbContext.Create(databasePath);
        using IDbContextTransaction transaction = db.Database.BeginTransaction();
        var workspaceId = workspace.Id.ToString("D");
        var organization = workspace.OrganizationId.ToString("D");
        WorkspaceRow? existing = db.Set<WorkspaceRow>().AsNoTracking().SingleOrDefault(row => row.WorkspaceId == workspaceId);
        if (existing is not null)
        {
            if (existing.OrganizationId != organization || existing.Code != workspace.Code || existing.Name != workspace.Name)
            {
                return false;
            }

            var retained = (from checkout in db.Set<WorkspaceRepositoryRow>().AsNoTracking()
                            join repository in db.Set<RepositoryRow>().AsNoTracking()
                                on new { checkout.RepositoryId, checkout.OrganizationId } equals new { repository.RepositoryId, repository.OrganizationId }
                            where checkout.WorkspaceId == workspaceId && checkout.OrganizationId == organization
                            select new { checkout.CheckoutPath, checkout.CheckoutName, repository.ShortName }).ToArray()
                .Select(row => (Path: (string?)row.CheckoutPath, Name: (string?)row.CheckoutName, ShortName: (string?)row.ShortName)).ToHashSet();
            cancellationToken.ThrowIfCancellationRequested();
            return retained.SetEquals(workspace.Repositories.Select(checkout =>
                ((string?)checkouts[checkout.RepositoryId].Path, (string?)checkout.CheckoutName, checkouts[checkout.RepositoryId].ShortName)));
        }

        db.Add(new WorkspaceRow(workspaceId, organization, workspace.Code, workspace.Name));
        foreach (WorkspaceRepository checkout in workspace.Repositories)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var repositoryId = checkout.RepositoryId.ToString("D");
            (string Path, string? ShortName) details = checkouts[checkout.RepositoryId];
            db.Add(new RepositoryRow
            {
                RepositoryId = repositoryId,
                OrganizationId = organization,
                Origin = RepositoryOrigin.Local.ToString(),
                ShortName = details.ShortName
            });
            db.Add(new WorkspaceRepositoryRow(repositoryId, workspaceId, organization,
                checkout.CheckoutName, checkout.CheckoutNameKey, details.Path));
        }

        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return true;
    }
}
