using Epic.Designer.Data.EntityFramework.Configurations;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework;

/// <summary>
/// The tables of Designer, the same for every database.
/// </summary>
public static class DesignerStorageModel
{
    /// <summary>
    /// Adds Designer's tables, keys, indexes, foreign keys and the check constraints whose SQL every database reads.
    /// </summary>
    /// <param name="model">The model of the context or of the migrations of a storage.</param>
    /// <remarks>
    /// The identities of the rows are supplied by the application. A storage keeps its database from generating them,
    /// and adds what is written in the SQL of its database: the collation of the names of concepts and fields, and the
    /// check that keeps the placement of a scenario complete.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        ArgumentNullException.ThrowIfNull(model);
        model.ApplyConfiguration(new DomainConfiguration());
        model.ApplyConfiguration(new ConceptConfiguration());
        model.ApplyConfiguration(new FieldConfiguration());
        model.ApplyConfiguration(new RelationshipConfiguration());
        model.ApplyConfiguration(new ScenarioConfiguration());
        model.ApplyConfiguration(new ScenarioCreationConfiguration());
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
    }
}
