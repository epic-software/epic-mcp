using Epic.Designer.Contracts;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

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
        new("DesignerProcessFlows") { DeleteGraph = DeleteFlowTree },
        new("DesignerRequirements"),
        new("DesignerWorkItemReferences"),
        new("DesignerGitRepositorySources"),
        new("DesignerConceptRelationships", DomainWorkspace),
        new("DesignerFields", DomainWorkspace),
        new("DesignerConcepts", DomainWorkspace),
        new("DesignerDomains"),
    ];

    private static int DeleteFlowTree(SqliteTransaction transaction, Guid workspaceId, CancellationToken cancellationToken)
    {
        using SqliteCommand delete = transaction.Connection!.CreateCommand();
        delete.Transaction = transaction;
        delete.Parameters.AddWithValue("$workspace", workspaceId.ToString("D"));
        delete.CommandText = """
            DELETE FROM DesignerProcessFlows AS parent
            WHERE parent.WorkspaceId = $workspace AND NOT EXISTS (
                SELECT 1 FROM DesignerProcessFlows child WHERE child.WorkspaceId = parent.WorkspaceId
                AND child.DomainId = parent.DomainId AND child.ParentFlowId = parent.Id
            );
            """;
        int total = 0;
        int deleted;
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
            deleted = delete.ExecuteNonQuery();
            total += deleted;
        } while (deleted != 0);

        delete.CommandText = "SELECT EXISTS (SELECT 1 FROM DesignerProcessFlows WHERE WorkspaceId = $workspace);";
        if (delete.ExecuteScalar() is 1L)
        {
            throw new DesignerConflictException("The Designer flow hierarchy contains a cycle. Resolve it before deleting the workspace.");
        }

        return total;
    }
}
