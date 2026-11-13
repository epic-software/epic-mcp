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
    }
}
