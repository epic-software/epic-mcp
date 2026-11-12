using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Catalog.Data.Sql;

/// <summary>
/// Projects catalog scalars without loading another owner's aggregates or deployment model.
/// </summary>
internal sealed class WorkspaceCatalogDbContext(DbContextOptions<WorkspaceCatalogDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Keeps standalone reads on the existing database without provisioning it.
    /// </summary>
    internal static WorkspaceCatalogDbContext Create(string path) => new(
        new DbContextOptionsBuilder<WorkspaceCatalogDbContext>()
            .UseSqlite(EpicDatabase.ConnectionString(path, SqliteOpenMode.ReadOnly)).Options);

    /// <summary>
    /// Enlists a separate change tracker without taking ownership of caller resources.
    /// </summary>
    internal static WorkspaceCatalogDbContext Borrow(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var db = new WorkspaceCatalogDbContext(new DbContextOptionsBuilder<WorkspaceCatalogDbContext>()
            .UseSqlite(connection, contextOwnsConnection: false).Options);
        if (transaction is not null) db.Database.UseTransaction(transaction);
        return db;
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<CatalogWorkspaceRow>(builder =>
        {
            builder.ToTable("Workspaces", table => table.ExcludeFromMigrations());
            builder.HasKey(row => row.WorkspaceId);
        });
        model.Entity<CatalogCheckoutRow>(builder =>
        {
            builder.ToTable("WorkspaceRepositories", table => table.ExcludeFromMigrations());
            builder.HasKey(row => row.RepositoryId);
        });
        model.Entity<CatalogRepositoryRow>(builder =>
        {
            builder.ToTable("Repositories", table => table.ExcludeFromMigrations());
            builder.HasKey(row => row.RepositoryId);
        });
        model.Entity<CatalogRemoteRow>(builder =>
        {
            builder.ToTable("RepositoryRemotes", table => table.ExcludeFromMigrations());
            builder.HasKey(row => new { row.RepositoryId, row.Ordinal });
        });
        model.Entity<CatalogProviderRow>(builder =>
        {
            builder.ToTable("ProviderConnections", table => table.ExcludeFromMigrations());
            builder.HasKey(row => row.ConnectionId);
        });
    }
}

/// <summary>
/// Keeps catalog GUIDs in their deployed canonical text representation for indexed comparisons.
/// </summary>
internal sealed record CatalogWorkspaceRow(string WorkspaceId, string OrganizationId, string Code, string Name);

/// <summary>
/// Retains both ownership keys so projections cannot admit assignments across organizations.
/// </summary>
internal sealed record CatalogCheckoutRow(string RepositoryId, string WorkspaceId, string OrganizationId,
    string CheckoutName, string? CheckoutPath);

/// <summary>
/// Allows observation admission without granting workspace membership or changing retained provenance.
/// </summary>
internal sealed record CatalogRepositoryRow(string RepositoryId, string OrganizationId, string Origin, string? ShortName);

/// <summary>
/// Leaves provider identity interpretation at the published DTO boundary.
/// </summary>
internal sealed record CatalogRemoteRow(string RepositoryId, int Ordinal, string? ConnectionId,
    string? RepositoryLocator, string? ProviderIdentity);

/// <summary>
/// Checks the provider columns required by catalog consumers without importing their domain.
/// </summary>
internal sealed record CatalogProviderRow(string ConnectionId, string OrganizationId, string Provider, string ServiceUrl);
