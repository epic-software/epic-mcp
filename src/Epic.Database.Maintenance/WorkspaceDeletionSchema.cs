using Epic.Infra.Sqlite;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Maintenance;

/// <summary>
/// Freezes the ownership rules installed by the workspace deletion migrations.
/// </summary>
public static partial class WorkspaceDeletionSchema
{
    internal const string Table = "WorkspaceDeletionOperations";
    internal const string GuardMessage = SqliteFailures.WorkspaceDeletionGuardMessage;
    internal const int Staging = 0;
    internal const int Committed = 1;
    internal const int Purging = 2;

    private const string RepositoryWorkspace = "(SELECT OwnerWorkspaceId FROM Repositories WHERE RepositoryId = @.RepositoryId)";
    private const string FindingWorkspace = "(SELECT r.OwnerWorkspaceId FROM Findings f JOIN Repositories r USING (RepositoryId) WHERE f.FindingId = @.FindingId)";
    private const string FlagWorkspace = "(SELECT r.OwnerWorkspaceId FROM Flags f JOIN Repositories r USING (RepositoryId) WHERE f.FlagId = @.FlagId)";
    private const string DossierWorkspace = "(SELECT WorkspaceId FROM IndexDossiers WHERE DossierId = @.DossierId)";
    private const string DomainWorkspace = "(SELECT WorkspaceId FROM DesignerDomains WHERE Id = @.DomainId)";

    // Dependents precede principals. The workspace id is globally unique, including across organizations.
    internal static IReadOnlyList<OwnedTable> Tables { get; } =
    [
        new("FindingCommentPublications", FindingWorkspace),
        new("FindingIssuePublications", FindingWorkspace),
        new("FindingRegistrationReceipts", FindingWorkspace),
        new("FindingDisplayNumbers", FindingWorkspace),
        new("FindingNotes", FindingWorkspace),
        new("FlagDecisions", RepositoryWorkspace),
        new("FlagDisplayNumbers", FlagWorkspace),
        new("Flags", RepositoryWorkspace),
        new("Findings", RepositoryWorkspace),
        new("ContentRevisions", RepositoryWorkspace),
        new("WorkspacePullRequestReviews", "(SELECT r.OwnerWorkspaceId FROM PullRequests p JOIN Repositories r USING (RepositoryId) WHERE p.PullRequestId = @.PullRequestId)"),
        new("PullRequests", RepositoryWorkspace),

        new("IndexDossierSources"),
        new("IndexDossierPageLinks", "(SELECT WorkspaceId FROM IndexDossierRevisions WHERE RevisionId = @.RevisionId)"),
        new("IndexDossierRevisions"),
        new("IndexRecordingRevisions", DossierWorkspace),
        new("IndexStatementRevisions", DossierWorkspace),
        new("IndexRecordings", DossierWorkspace),
        new("IndexDossiers"),
        new("IndexSummaryRequests"),
        new("IndexUploadReceipts"),
        new("IndexDocumentPayloads"),
        new("IndexDocuments"),
        new("IndexFolders"),
        new("Indexes"),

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

        new("WorkspaceCheckoutOperations"),
        new("WorkspaceCheckoutLinks"),
        new("WorkspaceCheckoutDeletions"),
        new("WorkspaceRecentSelections"),
        new("WorkspaceContextBindings"),
        new("WorkspaceProviderConnections"),
        new("WorkspaceRepositories"),
        new("RepositoryRemotes", RepositoryWorkspace),
        new("Repositories", "@.OwnerWorkspaceId"),
        new("Workspaces")
    ];

    /// <summary>
    /// Fences every scoped write on the SQLite connection that performs it, including writes reached by a child key.
    /// </summary>
    public static void AddGuards(MigrationBuilder migration)
    {
        foreach (OwnedTable table in Tables)
        {
            AddGuard(migration, table, "INSERT", [table.Owner("NEW")]);
            AddGuard(migration, table, "UPDATE", [table.Owner("OLD"), table.Owner("NEW")]);
            AddGuard(migration, table, "DELETE", [table.Owner("OLD")]);
        }
    }

    /// <summary>
    /// Drops the guards before removing their journal table.
    /// </summary>
    public static void DropGuards(MigrationBuilder migration)
    {
        foreach (OwnedTable table in Tables)
        {
            migration.Sql($"""
                DROP TRIGGER "GuardWorkspaceDeletion_{table.Name}_INSERT";
                DROP TRIGGER "GuardWorkspaceDeletion_{table.Name}_UPDATE";
                DROP TRIGGER "GuardWorkspaceDeletion_{table.Name}_DELETE";
                """);
        }
    }

    private static void AddGuard(MigrationBuilder migration, OwnedTable table, string verb, string[] owners) =>
        migration.Sql($"""
            CREATE TRIGGER "GuardWorkspaceDeletion_{table.Name}_{verb}" BEFORE {verb} ON "{table.Name}"
            WHEN EXISTS (SELECT 1 FROM "{Table}" WHERE Phase <> {Purging} AND WorkspaceId IN ({string.Join(", ", owners)}))
            BEGIN
                SELECT RAISE(ABORT, '{GuardMessage}');
            END;
            """);

    internal sealed record OwnedTable(string Name, string Ownership = "@.WorkspaceId")
    {
        internal string Owner(string row) => Ownership.Replace("@", row, StringComparison.Ordinal);
    }
}
