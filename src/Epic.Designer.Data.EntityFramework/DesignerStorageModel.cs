using Epic.Designer.Data.EntityFramework.Configurations;
using Epic.Designer.Data.EntityFramework.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.EntityFramework;

/// <summary>
/// The tables of Designer, and the methods through which a storage adds what it writes in the SQL of its own database.
/// </summary>
/// <remarks>
/// The rows of Designer stay internal to this library. A storage states what its database needs only through the
/// public methods here, so a storage on another database can state the same as the SQLite storage does.
/// </remarks>
public static class DesignerStorageModel
{
    /// <summary>
    /// Adds Designer's tables, keys, indexes, foreign keys and check constraints.
    /// </summary>
    /// <param name="model">The model of the context or of the migrations of a storage.</param>
    /// <remarks>
    /// <para>
    /// The SQL of the index filters and of the check constraints added here is SQL that SQLite and SQL Server read. A
    /// storage on a database that reads it otherwise states its own model.
    /// </para>
    /// <para>
    /// The identities of the rows are supplied by the application. A storage keeps its database from generating them,
    /// and adds what is written in the SQL of its database: the collation of the names of concepts and fields with
    /// <see cref="UseNameCollation"/>, the check that keeps the placement of a scenario complete with
    /// <see cref="AddPlacementCheck"/>, and the owners of the rows with <see cref="ConfigureOwnership"/>.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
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

    /// <summary>
    /// Gives the names of concepts and of fields the collation that compares them, so two names that the collation
    /// holds equal cannot both be kept in one context or one concept.
    /// </summary>
    /// <param name="model">The model, after <see cref="Configure"/>.</param>
    /// <param name="collation">The name of the collation in the database, such as <c>NOCASE</c> in SQLite.</param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="collation"/> is empty or white space.</exception>
    public static void UseNameCollation(ModelBuilder model, string collation)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(collation);
        model.Entity<ConceptRow>().Property(row => row.Name).UseCollation(collation);
        model.Entity<FieldRow>().Property(row => row.Name).UseCollation(collation);
    }

    /// <summary>
    /// Adds the check <c>CK_DesignerScenarios_Placement</c>, which keeps the placement of a scenario in the catalogue
    /// complete, to the table <c>DesignerScenarios</c>.
    /// </summary>
    /// <param name="model">The model, after <see cref="Configure"/>.</param>
    /// <param name="sql">
    /// The condition in the SQL of the database, over the columns <c>Section</c>, <c>SectionGroup</c>,
    /// <c>SectionOrder</c>, <c>Position</c> and <c>IsGroupOverview</c>.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="model"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="sql"/> is empty or white space.</exception>
    public static void AddPlacementCheck(ModelBuilder model, string sql)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        model.Entity<ScenarioRow>().ToTable("DesignerScenarios", table => table.HasCheckConstraint("CK_DesignerScenarios_Placement", sql));
    }

    /// <summary>
    /// Connects the rows that a workspace or a provider connection owns to the rows of their owners, which the model
    /// of the deployment supplies.
    /// </summary>
    /// <param name="model">The model, after <see cref="Configure"/>, with the rows of the owners in it.</param>
    /// <param name="workspace">Adds the foreign key to the row of a workspace.</param>
    /// <param name="providerConnection">Adds the foreign key to the row of a provider connection.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static void ConfigureOwnership(ModelBuilder model, IDesignerOwnerKey workspace, IDesignerOwnerKey providerConnection)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(providerConnection);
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
