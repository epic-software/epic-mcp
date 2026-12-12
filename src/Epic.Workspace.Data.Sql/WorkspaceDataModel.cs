using Epic.Infra.Sqlite;
using Epic.Workspace.Data.Sql.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Publishes the Workspace tables to the Workspace context and to deployment tooling, without loading another module's model.
/// </summary>
public static class WorkspaceDataModel
{
    /// <summary>
    /// Gives deployment code the Workspace principal without exposing its row.
    /// </summary>
    public static ISqliteForeignKeyTarget WorkspaceKey { get; } = new SqliteForeignKeyTarget<Rows.WorkspaceRow>();

    /// <summary>
    /// Exposes the durable repository identity to the deployment model.
    /// </summary>
    public static ISqliteForeignKeyTarget RepositoryKey { get; } = new SqliteForeignKeyTarget<Rows.RepositoryRow>();

    /// <summary>
    /// Gives deployment code the provider connection principal without exposing its row.
    /// </summary>
    public static ISqliteForeignKeyTarget ProviderConnectionKey { get; } = new SqliteForeignKeyTarget<Rows.ProviderConnectionRow>();

    /// <summary>
    /// Maps the Workspace tables, keys, relationships and constraints.
    /// </summary>
    /// <param name="model">The model builder of the Workspace context or of the deployment migration model.</param>
    /// <exception cref="ArgumentNullException">The model builder is null.</exception>
    /// <remarks>Retains supplied keys so EF cannot generate a different catalog identity.</remarks>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new WorkspaceConfiguration());
        EntityTypeBuilder<Rows.WorkspaceSetupDraftRow> setupDraft = model.Entity<Rows.WorkspaceSetupDraftRow>();
        setupDraft.ToTable("WorkspaceSetupDrafts").HasKey(row => row.DraftId);
        setupDraft.HasIndex(row => row.ExpiresUtcTicks);
        model.ApplyConfiguration(new WorkspaceContextBindingConfiguration());
        model.ApplyConfiguration(new WorkspaceRecentSelectionConfiguration());
        model.ApplyConfiguration(new WorkspaceRepositoryConfiguration());
        model.ApplyConfiguration(new WorkspaceCheckoutOperationConfiguration());
        model.ApplyConfiguration(new WorkspaceCheckoutDeletionConfiguration());
        model.ApplyConfiguration(new WorkspaceDeletionOperationConfiguration());
        model.ApplyConfiguration(new WorkspaceCheckoutLinkConfiguration());
        model.ApplyConfiguration(new ProviderConnectionConfiguration());
        model.ApplyConfiguration(new WorkspaceProviderConnectionConfiguration());
        model.ApplyConfiguration(new RepositoryRemoteConfiguration());
        model.ApplyConfiguration(new RepositoryConfiguration());
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(WorkspaceDataModel).Assembly);
    }
}
