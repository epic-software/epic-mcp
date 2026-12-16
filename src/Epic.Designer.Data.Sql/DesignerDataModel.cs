using Epic.Designer.Data.EntityFramework;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Supplies one Designer-owned model for runtime and deployment.
/// </summary>
public static class DesignerDataModel
{
    /// <summary>
    /// Configures Designer's tables, keys and source constraints.
    /// </summary>
    /// <remarks>
    /// The tables every storage of Designer has come from <see cref="DesignerStorageModel"/>. This SQLite model adds what
    /// is written in SQLite's SQL: the <c>NOCASE</c> collation of the names of concepts and fields, and the check that
    /// keeps the placement of a scenario complete, which trims names with <c>trim</c> and <c>char</c>.
    /// </remarks>
    public static void Configure(ModelBuilder model)
    {
        DesignerStorageModel.Configure(model);
        model.Entity<ConceptRow>().Property(row => row.Name).UseCollation("NOCASE");
        model.Entity<FieldRow>().Property(row => row.Name).UseCollation("NOCASE");
        model.Entity<ScenarioRow>().ToTable("DesignerScenarios", table => table.HasCheckConstraint("CK_DesignerScenarios_Placement",
            "((Section IS NULL AND SectionGroup IS NULL AND SectionOrder IS NULL AND Position IS NULL AND IsGroupOverview = 0) " +
            "OR (Section IS NOT NULL AND SectionOrder IS NOT NULL AND SectionOrder >= 0 AND Position IS NOT NULL AND Position >= 0)) " +
            "AND IsGroupOverview IN (0, 1) AND (IsGroupOverview = 0 OR (" +
            "Section IS NOT NULL AND trim(Section, char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)) <> '' " +
            "AND SectionGroup IS NOT NULL AND trim(SectionGroup, char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)) <> ''))"));
        SqliteGuidConverter.KeepSuppliedIdentities(model, typeof(DesignerStorageModel).Assembly);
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
