using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class ScopeCallerIdentitiesToWorkspaces : Migration
{
    /// <summary>
    /// Identifies the migration whose writes and history must commit together.
    /// </summary>
    internal const string Id = "20261203152341_ScopeCallerIdentitiesToWorkspaces";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Prepare the workspace identity upgrade using epic database prepare.");

    /// <summary>
    /// Backfills caller identities and enforces their workspace ownership under one writer transaction.
    /// </summary>
    internal static void BuildAtomicUpgrade(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RequestId",
            table: "IndexUploadReceipts",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "PublicId",
            table: "IndexDossiers",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "PublicId",
            table: "IndexDossierRevisions",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "WorkspaceId",
            table: "IndexDossierRevisions",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "RequestId",
            table: "DesignerImplementationUpdates",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        // Earlier rows used public identities as storage keys. Keep the existing foreign keys and receipts intact.
        migrationBuilder.Sql("""
            UPDATE IndexUploadReceipts SET RequestId = UploadId;
            UPDATE IndexDossiers SET PublicId = DossierId;
            UPDATE IndexDossierRevisions
            SET PublicId = RevisionId,
                WorkspaceId = (SELECT WorkspaceId FROM IndexDossiers WHERE IndexDossiers.DossierId = IndexDossierRevisions.DossierId);
            UPDATE DesignerImplementationUpdates SET RequestId = Id;
            """);

        migrationBuilder.CreateIndex(
            name: "IX_IndexUploadReceipts_WorkspaceId_RequestId",
            table: "IndexUploadReceipts",
            columns: new[] { "WorkspaceId", "RequestId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossiers_WorkspaceId_PublicId",
            table: "IndexDossiers",
            columns: new[] { "WorkspaceId", "PublicId" },
            unique: true);

        migrationBuilder.DropForeignKey(
            name: "FK_IndexDossierRevisions_IndexDossiers_DossierId",
            table: "IndexDossierRevisions");

        migrationBuilder.AddUniqueConstraint(
            name: "AK_IndexDossiers_DossierId_WorkspaceId",
            table: "IndexDossiers",
            columns: new[] { "DossierId", "WorkspaceId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierRevisions_DossierId_WorkspaceId",
            table: "IndexDossierRevisions",
            columns: new[] { "DossierId", "WorkspaceId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossierRevisions_WorkspaceId_PublicId",
            table: "IndexDossierRevisions",
            columns: new[] { "WorkspaceId", "PublicId" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_IndexDossierRevisions_IndexDossiers_DossierId_WorkspaceId",
            table: "IndexDossierRevisions",
            columns: new[] { "DossierId", "WorkspaceId" },
            principalTable: "IndexDossiers",
            principalColumns: new[] { "DossierId", "WorkspaceId" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerImplementationUpdates_WorkspaceId_RequestId",
            table: "DesignerImplementationUpdates",
            columns: new[] { "WorkspaceId", "RequestId" },
            unique: true);

        migrationBuilder.DropUniqueConstraint(
            name: "AK_IndexRecordings_DossierId_RecordingId",
            table: "IndexRecordings");

        migrationBuilder.DropPrimaryKey(
            name: "PK_IndexRecordings",
            table: "IndexRecordings");

        migrationBuilder.AddPrimaryKey(
            name: "PK_IndexRecordings",
            table: "IndexRecordings",
            columns: new[] { "DossierId", "RecordingId" });

        migrationBuilder.CreateIndex(
            name: "IX_IndexRecordings_RecordingId",
            table: "IndexRecordings",
            column: "RecordingId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Workspace-scoped identities cannot be downgraded. Restore a matching database backup.");
}
