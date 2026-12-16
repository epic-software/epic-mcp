using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Stores;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Publishes the catalog facts that Workspace owns: workspaces, their checkouts and the hosted remotes of repositories.
/// </summary>
/// <remarks>
/// Every member hides workspaces outside the operator's limit, and the repositories that belong only to
/// them, as if they were not registered. An admitted checkout can supply the assignment for a metadata read.
/// Every member reads one committed state in its own transaction.
/// Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
public sealed class SqliteWorkspaceCatalogQueryService : IWorkspaceCatalogQueryService, IWorkspaceDirectory, IWorkspaceCatalogReader
{
    private readonly WorkspaceUnitOfWork _unitOfWork;
    private readonly WorkspaceAccess _access;
    private readonly Guid[]? _permitted;

    /// <summary>
    /// Creates a catalog over one database file, outside a service container.
    /// </summary>
    /// <param name="databasePath">The existing Workspace database file.</param>
    /// <param name="access">The operator's workspace limit. Null permits every workspace.</param>
    /// <remarks>
    /// For tests and tools. A host composes the catalog through
    /// <see cref="WorkspacePersistence.AddWorkspacePersistence"/>, which shares one unit of work between the adapters.
    /// </remarks>
    public SqliteWorkspaceCatalogQueryService(string databasePath, WorkspaceAccess? access = null)
        : this(new WorkspaceUnitOfWork(new DatabaseFileContextFactory(databasePath)), access ?? WorkspaceAccess.Unrestricted)
    {
    }

    /// <summary>
    /// Creates the catalog of a composed host.
    /// </summary>
    /// <param name="unitOfWork">Runs each query in its own read transaction.</param>
    /// <param name="access">The operator's workspace limit.</param>
    internal SqliteWorkspaceCatalogQueryService(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access)
    {
        _unitOfWork = unitOfWork;
        _access = access;
        _permitted = access.Workspaces?.ToArray();
    }

    /// <inheritdoc/>
    public Task<WorkspaceCatalogEntry[]> ReadAsync(Guid organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(_unitOfWork.Read(db => new WorkspaceStore(db).Catalog(organizationId, _permitted, cancellationToken), cancellationToken));

    /// <inheritdoc/>
    public Task<IReadOnlyList<WorkspaceSummary>> ListAsync(Guid? organizationId, CancellationToken cancellationToken) =>
        Task.FromResult(ListWorkspaces(organizationId, cancellationToken));

    /// <inheritdoc/>
    public Task<WorkspaceSummary?> FindAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        Task.FromResult(FindWorkspace(workspaceId, cancellationToken));

    /// <inheritdoc/>
    public WorkspaceAccess Access => _access;

    /// <inheritdoc/>
    public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        _unitOfWork.Read(
            db => new WorkspaceStore(db).List(organizationId, _permitted, cancellationToken).Select(CatalogRowMapper.ToSummary).ToArray(),
            cancellationToken);

    /// <inheritdoc/>
    public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_access.Allows(workspaceId))
        {
            return null;
        }

        return _unitOfWork.Read(
            db => new WorkspaceStore(db).Find(workspaceId) is { } row ? CatalogRowMapper.ToSummary(row) : null,
            cancellationToken);
    }

    /// <inheritdoc/>
    public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_access.Allows(workspaceId))
        {
            return [];
        }

        return _unitOfWork.Read(
            db => new RepositoryStore(db).ListCheckouts(workspaceId, organizationId, cancellationToken),
            cancellationToken);
    }

    /// <inheritdoc/>
    public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) =>
        _unitOfWork.Read(
            db =>
            {
                var repositories = new RepositoryStore(db);
                // A limited host knows a repository only through a checkout in one of its workspaces.
                if (_permitted is { } permitted && !repositories.IsCheckedOutIn(repositoryId, permitted))
                {
                    return null;
                }

                return repositories.FindWithHostedRemotes(repositoryId, cancellationToken);
            },
            cancellationToken);

    /// <inheritdoc/>
    public RepositoryRegistration? FindAssignedRepository(RepositoryCheckout checkout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkout);
        cancellationToken.ThrowIfCancellationRequested();
        return _access.Allows(checkout.WorkspaceId)
            ? _unitOfWork.Read(db => new RepositoryStore(db)
                .FindWithHostedRemotes(checkout.RepositoryId, cancellationToken), cancellationToken)
            : null;
    }

    // Gives the path-based constructor its contexts. A composed host uses the registered factory instead.
    private sealed class DatabaseFileContextFactory(string databasePath) : IDbContextFactory<WorkspaceDbContext>
    {
        public WorkspaceDbContext CreateDbContext() => WorkspaceDbContext.Create(databasePath);
    }
}
