using Epic.DomainDrivenDesign.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Workspace.Data.Sql;
using Epic.Reviews.Data.Sql;
using Epic.Index.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns the authoritative SQLite model and migration history.
/// </summary>
internal sealed class EpicDbContext(DbContextOptions<EpicDbContext> options) : DbContext(options)
{
    private static readonly ReviewMaterialization Materialization = new();

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder options) => options.AddInterceptors(Materialization);

    /// <inheritdoc/>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ReviewsChangeTracking.PrepareChanges(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc/>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ReviewsChangeTracking.PrepareChanges(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        WorkspaceDataModel.Configure(model);
        DomainDrivenDesignDataModel.Configure(model);
        ReviewsDataModel.Configure(model);
        IndexDataModel.Configure(model);
        SettingsDataModel.Configure(model);
        AddReference(model, "ContentRevisions", "Repositories", "RepositoryId");
        AddReference(model, "PullRequests", "Repositories", "RepositoryId");
        AddReference(model, "Indexes", "Workspaces", "WorkspaceId");
    }

    // Deployment owns cross-owner constraints; the published model keeps private row types out of its source contracts.
    private static void AddReference(ModelBuilder model, string table, string principalTable, string foreignKey)
    {
        var dependent = model.Model.GetEntityTypes().Single(entity => entity.GetTableName() == table);
        var principal = model.Model.GetEntityTypes().Single(entity => entity.GetTableName() == principalTable);
        model.Entity(dependent.ClrType).HasOne(principal.ClrType).WithMany()
            .HasForeignKey(foreignKey).OnDelete(DeleteBehavior.Restrict);
    }
}
