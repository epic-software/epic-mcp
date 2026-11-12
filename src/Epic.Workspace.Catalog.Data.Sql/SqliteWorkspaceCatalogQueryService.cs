using Epic.Reviews.Contracts.Repositories;
using System.Text.Json;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Catalog.Data.Sql;

/// <summary>
/// Projects catalog facts through EF without weakening membership checks.
/// </summary>
/// <remarks>
/// File-based instances use an operation-owned read-only context. Borrowed instances enlist in the
/// supplied transaction without disposing caller resources. Callers must serialize their use.
/// Provider calls and database migrations are outside this adapter.
/// </remarks>
public sealed class SqliteWorkspaceCatalogQueryService : IWorkspaceCatalogQueryService
{
    private readonly string? databasePath;
    private readonly SqliteConnection? connection;
    private readonly SqliteTransaction? transaction;

    /// <summary>
    /// Gives standalone consumers short-lived read-only catalog contexts.
    /// </summary>
    /// <param name="databasePath">The existing SQLite database file to open on each operation.</param>
    public SqliteWorkspaceCatalogQueryService(string databasePath) => this.databasePath = databasePath;

    /// <summary>
    /// Keeps catalog reads in the caller's snapshot without owning its connection or transaction.
    /// </summary>
    /// <param name="connection">A non-null open SQLite connection owned by the caller.</param>
    /// <param name="transaction">The active transaction on that connection, or null for independent reads.</param>
    public SqliteWorkspaceCatalogQueryService(SqliteConnection connection, SqliteTransaction? transaction = null)
    {
        this.connection = connection;
        this.transaction = transaction;
    }

    /// <summary>
    /// Preserves EF admission transactions while returning only the published catalog port.
    /// </summary>
    /// <param name="db">The caller-owned SQLite context. Its connection is opened if needed.</param>
    /// <returns>A query adapter borrowing the context's connection and current transaction.</returns>
    /// <remarks>Keep the context and transaction alive for the adapter's lifetime. The caller owns connection closure.</remarks>
    public static IWorkspaceCatalogQueryService InContext(DbContext db)
    {
        if (db.Database.GetDbConnection().State != System.Data.ConnectionState.Open) db.Database.OpenConnection();
        return new SqliteWorkspaceCatalogQueryService((SqliteConnection)db.Database.GetDbConnection(),
            (SqliteTransaction?)db.Database.CurrentTransaction?.GetDbTransaction());
    }

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        Execute(db =>
        {
            var query = db.Set<CatalogWorkspaceRow>().AsNoTracking();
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
            var id = workspaceId.ToString("D");
            return Read(db.Set<CatalogWorkspaceRow>().AsNoTracking().Where(row => row.WorkspaceId == id)
                .Select(row => new WorkspaceSummary(Guid.Parse(row.WorkspaceId), Guid.Parse(row.OrganizationId), row.Code, row.Name)), cancellationToken).SingleOrDefault();
        }, cancellationToken);

    /// <inheritdoc/>
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
        CancellationToken cancellationToken = default) => Execute(db =>
    {
        var id = workspaceId.ToString("D");
        var workspaces = db.Set<CatalogWorkspaceRow>().AsNoTracking().Where(row => row.WorkspaceId == id);
        if (organizationId is { } organization)
        {
            var scope = organization.ToString("D");
            workspaces = workspaces.Where(row => row.OrganizationId == scope);
        }
        var query = from checkout in db.Set<CatalogCheckoutRow>().AsNoTracking()
                    join workspace in workspaces
                        on new { checkout.WorkspaceId, checkout.OrganizationId } equals new { workspace.WorkspaceId, workspace.OrganizationId }
                    join repository in db.Set<CatalogRepositoryRow>().AsNoTracking()
                        on new { checkout.RepositoryId, checkout.OrganizationId } equals new { repository.RepositoryId, repository.OrganizationId }
                    orderby checkout.CheckoutName, checkout.RepositoryId
                    select new RepositoryCheckout(Guid.Parse(workspace.WorkspaceId), workspace.Name, Guid.Parse(repository.RepositoryId),
                        checkout.CheckoutName, repository.ShortName, checkout.CheckoutPath);
        return Read(query, cancellationToken);
    }, cancellationToken);

    /// <inheritdoc/>
    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => Execute(db =>
    {
        var id = repositoryId.ToString("D");
        var query = from repository in db.Set<CatalogRepositoryRow>().AsNoTracking()
                    where repository.RepositoryId == id
                    join remote in db.Set<CatalogRemoteRow>().AsNoTracking().Where(row => row.ConnectionId != null)
                        on repository.RepositoryId equals remote.RepositoryId into remotes
                    from remote in remotes.DefaultIfEmpty()
                    orderby remote.Ordinal
                    select new { remote.ConnectionId, remote.RepositoryLocator, remote.ProviderIdentity };
        var rows = Read(query, cancellationToken);
        return rows.Length == 0 ? null : new RepositoryRegistration(repositoryId, rows.Where(row => row.ConnectionId is not null)
            .Select(row => new HostedRepository(Guid.Parse(row.ConnectionId!), row.RepositoryLocator!,
                row.ProviderIdentity is null ? null : ProviderIdentity(row.ProviderIdentity))).ToArray());
    }, cancellationToken);

    private T Execute<T>(Func<WorkspaceCatalogDbContext, T> read, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var db = connection is null ? WorkspaceCatalogDbContext.Create(databasePath!)
            : WorkspaceCatalogDbContext.Borrow(connection, transaction);
        var result = read(db);
        token.ThrowIfCancellationRequested();
        return result;
    }

    private static ProviderRepositoryDto ProviderIdentity(string json)
    {
        var identity = JsonSerializer.Deserialize<ProviderRepositoryDto>(json)
            ?? throw new InvalidDataException("Stored provider repository identity is missing.");
        return new(identity.Provider, identity.Organization, identity.NativeRepositoryId);
    }

    private static T[] Read<T>(IQueryable<T> query, CancellationToken token)
    {
        var rows = new List<T>();
        token.ThrowIfCancellationRequested();
        using var reader = query.AsEnumerable().GetEnumerator();
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!reader.MoveNext()) break;
            rows.Add(reader.Current);
        }
        token.ThrowIfCancellationRequested();
        return rows.ToArray();
    }
}
