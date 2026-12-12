using Epic.Infra.Sqlite;

namespace Epic.Designer.Data.Sql;

/// <summary>
/// Defines the workspace ownership path and deletion order for the Designer SQL model.
/// </summary>
public static class DesignerWorkspaceRows
{
    private const string DomainWorkspace = "(SELECT WorkspaceId FROM DesignerDomains WHERE Id = @.DomainId)";

    /// <summary>
    /// Lists dependents before their principals.
    /// </summary>
    public static IReadOnlyList<WorkspaceOwnedTable> Tables { get; } =
    [
        new("DesignerCodeLocations", "(SELECT WorkspaceId FROM DesignerImplementationUpdates WHERE Id = @.ImplementationUpdateId)"),
        new("DesignerGitSourceBaselines", "(SELECT WorkspaceId FROM DesignerImplementationUpdates WHERE Id = @.ImplementationUpdateId)"),
        new("DesignerImplementationUpdates"),
        new("DesignerRequirementWorkItems"),
        new("DesignerScenarioWorkItems"),
        new("DesignerScenarioCreations"),
        new("DesignerScenarios"),
        new("DesignerStepRequirements"),
        new("DesignerProcessSteps"),
        new("DesignerProcessFlows"),
        new("DesignerRequirements"),
        new("DesignerWorkItemReferences"),
        new("DesignerGitRepositorySources"),
        new("DesignerConceptRelationships", DomainWorkspace),
        new("DesignerFields", DomainWorkspace),
        new("DesignerConcepts", DomainWorkspace),
        new("DesignerDomains"),
    ];
}
