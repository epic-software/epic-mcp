using Epic.DomainDrivenDesign.Data.Sql;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;

namespace Epic.Database.Migrations;

/// <summary>
/// Owns the authoritative SQLite model and migration history.
/// </summary>
/// <remarks>Deployment tooling owns this complete model. Runtime module adapters use their own models and operation contexts.</remarks>
public sealed class EpicDbContext(DbContextOptions<EpicDbContext> options) : DbContext(options)
{
    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder options) => ReviewsDataModel.ConfigureRuntime(options);

    /// <inheritdoc/>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ReviewsDataModel.PrepareChanges(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc/>
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ReviewsDataModel.PrepareChanges(this);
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
