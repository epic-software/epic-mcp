using Epic.Designer.Data.Sql;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql;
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
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) => SqliteStorageConventions.Configure(configurationBuilder);

    /// <inheritdoc/>
    protected override void OnConfiguring(DbContextOptionsBuilder options) => ReviewsDataModel.ConfigureRuntime(options);

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder model)
    {
        WorkspaceDataModel.Configure(model);
        ReviewsDataModel.Configure(model);
        IndexDataModel.Configure(model);
        SettingsDataModel.Configure(model);
        DesignerDataModel.Configure(model);
        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);
        ReviewsDataModel.ConfigureOwnership(model, WorkspaceDataModel.RepositoryKey);
        IndexDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey);
    }
}
