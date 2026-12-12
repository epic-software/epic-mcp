using Epic.Database.Maintenance;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class HardenWorkspaceDeletion : Migration
{
    /// <summary>
    /// Identifies the rebuild whose guards and history commit with the new schema.
    /// </summary>
    internal const string Id = "20261212014815_HardenWorkspaceDeletion";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Run the Epic database preparer to upgrade workspace deletion.");

    /// <summary>
    /// Changes the journal and ownership tables while the preparer holds the schema writer.
    /// </summary>
    internal static void BuildAtomicUpgrade(MigrationBuilder migrationBuilder)
    {
        VerifyOwnership(migrationBuilder);
        WorkspaceDeletionSchema.DropGuards(migrationBuilder);

        migrationBuilder.DropPrimaryKey(
            name: "PK_WorkspaceDeletionOperations",
            table: "WorkspaceDeletionOperations");

        migrationBuilder.DropIndex(
            name: "IX_WorkspaceDeletionOperations_OperationId",
            table: "WorkspaceDeletionOperations");

        migrationBuilder.DropCheckConstraint(
            name: "CK_WorkspaceDeletionOperations_Phase",
            table: "WorkspaceDeletionOperations");

        migrationBuilder.AddColumn<long>(
            name: "DeletionRevision",
            table: "Workspaces",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        migrationBuilder.AddColumn<long>(
            name: "SettledUtcTicks",
            table: "WorkspaceDeletionOperations",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddPrimaryKey(
            name: "PK_WorkspaceDeletionOperations",
            table: "WorkspaceDeletionOperations",
            column: "OperationId");

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceDeletionOperations_Folder",
            table: "WorkspaceDeletionOperations",
            column: "Folder",
            unique: true,
            filter: "Folder IS NOT NULL AND Phase IN (0, 1, 2)");

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceDeletionOperations_WorkspaceId",
            table: "WorkspaceDeletionOperations",
            column: "WorkspaceId",
            unique: true,
            filter: "Phase IN (0, 1, 2)");

        migrationBuilder.AddCheckConstraint(
            name: "CK_WorkspaceDeletionOperations_Phase",
            table: "WorkspaceDeletionOperations",
            sql: "Phase IN (0, 1, 2, 3, 4)");

        migrationBuilder.AddForeignKey(
            name: "FK_ContentRevisions_Repositories_RepositoryId",
            table: "ContentRevisions",
            column: "RepositoryId",
            principalTable: "Repositories",
            principalColumn: "RepositoryId",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Indexes_Workspaces_WorkspaceId",
            table: "Indexes",
            column: "WorkspaceId",
            principalTable: "Workspaces",
            principalColumn: "WorkspaceId",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PullRequests_Repositories_RepositoryId",
            table: "PullRequests",
            column: "RepositoryId",
            principalTable: "Repositories",
            principalColumn: "RepositoryId",
            onDelete: ReferentialAction.Restrict);
    }


    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the database backup that matches the earlier Epic package.");

    private static void VerifyOwnership(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TEMP TABLE WorkspaceDeletionUpgradeProblem (Reason TEXT NOT NULL);
        CREATE TEMP TRIGGER StopWorkspaceDeletionUpgrade BEFORE INSERT ON WorkspaceDeletionUpgradeProblem
        BEGIN
            SELECT RAISE(ABORT, NEW.Reason);
        END;

        INSERT INTO WorkspaceDeletionUpgradeProblem
        SELECT 'Settle the retained workspace deletion before upgrading: ' || OperationId
        FROM WorkspaceDeletionOperations LIMIT 1;

        INSERT INTO WorkspaceDeletionUpgradeProblem
        SELECT 'Missing repository owner for ContentRevisions.RepositoryId: ' || c.RepositoryId
        FROM ContentRevisions c LEFT JOIN Repositories r USING (RepositoryId)
        WHERE r.RepositoryId IS NULL LIMIT 1;

        INSERT INTO WorkspaceDeletionUpgradeProblem
        SELECT 'Missing repository owner for PullRequests.RepositoryId: ' || p.RepositoryId
        FROM PullRequests p LEFT JOIN Repositories r USING (RepositoryId)
        WHERE r.RepositoryId IS NULL LIMIT 1;

        INSERT INTO WorkspaceDeletionUpgradeProblem
        SELECT 'Missing workspace owner for Indexes.WorkspaceId: ' || i.WorkspaceId
        FROM Indexes i LEFT JOIN Workspaces w USING (WorkspaceId)
        WHERE w.WorkspaceId IS NULL LIMIT 1;

        INSERT INTO WorkspaceDeletionUpgradeProblem
        SELECT 'Invalid workspace owner for IndexDossierSources.RevisionId: ' || s.RevisionId
        FROM IndexDossierSources s
        JOIN IndexDossierRevisions r USING (RevisionId)
        JOIN IndexDossiers d ON d.DossierId = r.DossierId
        WHERE s.WorkspaceId <> r.WorkspaceId OR s.IndexKey <> d.IndexKey LIMIT 1;

        DROP TABLE WorkspaceDeletionUpgradeProblem;
        """);
}
