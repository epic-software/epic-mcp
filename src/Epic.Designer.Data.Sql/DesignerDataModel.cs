using Epic.Designer.Data.Sql.Configurations;
using Epic.Designer.Data.Sql.Rows;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Supplies one Designer-owned model for runtime and deployment.
/// </summary>
public static class DesignerDataModel
{
    /// <summary>
    /// Stores an instant as its UTC ticks, shared by every Designer configuration that maps one.
    /// </summary>
    internal static readonly ValueConverter<DateTimeOffset, long> s_instant = new(value => value.UtcTicks,
        value => new DateTimeOffset(value, TimeSpan.Zero));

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
        ConfigureIdentities(model, new SqliteGuidConverter());
    }

    private static void ConfigureIdentities(ModelBuilder model, ValueConverter ids)
    {
        IEnumerable<IMutableProperty> identities = model.Model.GetEntityTypes()
            .Where(type => type.ClrType.Assembly == typeof(DesignerDataModel).Assembly)
            .SelectMany(type => type.GetProperties())
            .Where(property => property.ClrType == typeof(Guid) || property.ClrType == typeof(Guid?));
        foreach (IMutableProperty identity in identities)
        {
            identity.SetValueConverter(ids);
            identity.ValueGenerated = ValueGenerated.Never;
        }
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
