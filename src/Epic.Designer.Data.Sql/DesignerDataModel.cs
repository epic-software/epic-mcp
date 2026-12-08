using Epic.Designer.Data.Sql.Configurations;
using Epic.Designer.Data.Sql.Rows;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Supplies one Designer-owned model for runtime and deployment.
/// </summary>
public static class DesignerDataModel
{
    private static readonly DesignerNameKeys s_nameKeys = new();

    /// <summary>
    /// Installs the same deterministic name key on runtime and migration connections.
    /// </summary>
    public static void ConfigureRuntime(DbContextOptionsBuilder options) => options.AddInterceptors(s_nameKeys);

    /// <summary>
    /// Configures Designer's tables, keys and source constraints.
    /// </summary>
    public static void Configure(ModelBuilder model)
    {
        model.ApplyConfiguration(new DomainConfiguration());
        model.ApplyConfiguration(new ConceptConfiguration());
        model.ApplyConfiguration(new FieldConfiguration());
        model.ApplyConfiguration(new RelationshipConfiguration());
        model.ApplyConfiguration(new ScenarioConfiguration());
        model.ApplyConfiguration(new FlowConfiguration());
        model.ApplyConfiguration(new StepConfiguration());
        model.ApplyConfiguration(new RequirementConfiguration());
        model.ApplyConfiguration(new StepRequirementConfiguration());
        model.ApplyConfiguration(new GitSourceConfiguration());
        model.ApplyConfiguration(new UpdateConfiguration());
        model.ApplyConfiguration(new BaselineConfiguration());
        model.ApplyConfiguration(new CodeLocationConfiguration());
        model.ApplyConfiguration(new WorkItemReferenceConfiguration());
        model.ApplyConfiguration(new ScenarioWorkItemConfiguration());
        model.ApplyConfiguration(new RequirementWorkItemConfiguration());
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(DesignerDataModel).Assembly);
    }

    /// <summary>
    /// Connects Designer ownership to the principals supplied by the deployment model.
    /// </summary>
    public static void ConfigureOwnership(ModelBuilder model, ISqliteForeignKeyTarget workspace, ISqliteForeignKeyTarget providerConnection)
    {
        workspace.Reference(model.Entity<DomainRow>(), row => row.WorkspaceId);
        workspace.Reference(model.Entity<FlowRow>(), row => row.WorkspaceId);
        workspace.Reference(model.Entity<ScenarioRow>(), row => row.WorkspaceId);
        workspace.Reference(model.Entity<RequirementRow>(), row => row.WorkspaceId);
        workspace.Reference(model.Entity<GitSourceRow>(), row => row.WorkspaceId);
        providerConnection.Reference(model.Entity<GitSourceRow>(), row => row.ProviderConnectionId);
        workspace.Reference(model.Entity<WorkItemReferenceRow>(), row => row.WorkspaceId);
        providerConnection.Reference(model.Entity<WorkItemReferenceRow>(), row => row.ProviderConnectionId);
    }
}
