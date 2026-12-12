using Epic.Infra.Sqlite;
using Epic.Workspace.Data.Sql.Rows;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Holds the Workspace tables for one unit of work, independently of other module models.
/// </summary>
/// <remarks>
/// Operation contexts are not thread-safe. Dispose each context after its unit of work. Deployment owns
/// migrations. The typed query roots are internal because the rows are. Every table is named by its
/// configuration, so the name of a root does not name a table.
/// </remarks>
/// <param name="options">The provider and connection settings of this context.</param>
internal sealed class WorkspaceDbContext(DbContextOptions<WorkspaceDbContext> options) : DbContext(options)
{
    /// <summary>
    /// The workspaces.
    /// </summary>
    internal DbSet<WorkspaceRow> Workspaces => Set<WorkspaceRow>();

    /// <summary>
    /// The unconsumed setup drafts shared by hosts using this catalog.
    /// </summary>
    internal DbSet<WorkspaceSetupDraftRow> WorkspaceSetupDrafts => Set<WorkspaceSetupDraftRow>();

    /// <summary>
    /// The checkouts of repositories in workspaces.
    /// </summary>
    internal DbSet<WorkspaceRepositoryRow> WorkspaceRepositories => Set<WorkspaceRepositoryRow>();

    /// <summary>
    /// The checkout operations that hosts run or that failed, one per checkout name key of a workspace.
    /// </summary>
    internal DbSet<WorkspaceCheckoutOperationRow> WorkspaceCheckoutOperations => Set<WorkspaceCheckoutOperationRow>();

    /// <summary>
    /// The checkout deletions that must be recovered after interruption.
    /// </summary>
    internal DbSet<WorkspaceCheckoutDeletionRow> WorkspaceCheckoutDeletions => Set<WorkspaceCheckoutDeletionRow>();

    /// <summary>
    /// Operations whose folder claims survive the catalog purge.
    /// </summary>
    internal DbSet<WorkspaceDeletionOperationRow> WorkspaceDeletionOperations => Set<WorkspaceDeletionOperationRow>();

    /// <summary>
    /// The verified links whose catalog assignment still needs to commit.
    /// </summary>
    internal DbSet<WorkspaceCheckoutLinkRow> WorkspaceCheckoutLinks => Set<WorkspaceCheckoutLinkRow>();

    /// <summary>
    /// The repositories.
    /// </summary>
    internal DbSet<RepositoryRow> Repositories => Set<RepositoryRow>();

    /// <summary>
    /// The provider endpoints hosting repository remotes.
    /// </summary>
    internal DbSet<ProviderConnectionRow> ProviderConnections => Set<ProviderConnectionRow>();

    /// <summary>
    /// The links that say which workspace uses which provider endpoint.
    /// </summary>
    internal DbSet<WorkspaceProviderConnectionRow> WorkspaceProviderConnections => Set<WorkspaceProviderConnectionRow>();

    /// <summary>
    /// The remotes retained for registered repositories.
    /// </summary>
    internal DbSet<RepositoryRemoteRow> RepositoryRemotes => Set<RepositoryRemoteRow>();

    /// <summary>
    /// The bindings of external chats and projects to workspaces.
    /// </summary>
    internal DbSet<WorkspaceContextBindingRow> WorkspaceContextBindings => Set<WorkspaceContextBindingRow>();

    /// <summary>
    /// The most recent workspace selection of each host account.
    /// </summary>
    internal DbSet<WorkspaceRecentSelectionRow> WorkspaceRecentSelections => Set<WorkspaceRecentSelectionRow>();

    /// <inheritdoc/>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder) => WorkspaceDataModel.Configure(modelBuilder);

    /// <summary>
    /// Creates an operation-owned context for the selected database file and access mode.
    /// </summary>
    /// <param name="path">The SQLite database file path.</param>
    /// <param name="mode">The open mode; the default requires an existing database.</param>
    /// <returns>A new context that the caller must dispose. No connection or transaction is borrowed.</returns>
    /// <remarks>For schema verification. Storage operations receive their contexts from a factory, through the unit of work.</remarks>
    internal static WorkspaceDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) =>
        new(new DbContextOptionsBuilder<WorkspaceDbContext>().UseSqlite(EpicDatabase.ConnectionString(path, mode)).Options);
}
