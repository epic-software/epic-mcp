using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261215045928_KeepEachPageInOneDossier : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexRecordings_RecordingId",
            table: "IndexRecordings");

        migrationBuilder.AddColumn<string>(
            name: "WorkspaceId",
            table: "IndexRecordings",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        // A retained page belongs to the workspace of its dossier. The column is added without a rebuild of the table,
        // so objects of the database that depend on the table stay.
        migrationBuilder.Sql("""
            UPDATE IndexRecordings
            SET WorkspaceId = (SELECT IndexDossiers.WorkspaceId FROM IndexDossiers WHERE IndexDossiers.DossierId = IndexRecordings.DossierId);
            """);

        migrationBuilder.CreateIndex(
            name: "IX_IndexRecordings_WorkspaceId_RecordingId",
            table: "IndexRecordings",
            columns: new[] { "WorkspaceId", "RecordingId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexRecordings_WorkspaceId_RecordingId",
            table: "IndexRecordings");

        migrationBuilder.DropColumn(
            name: "WorkspaceId",
            table: "IndexRecordings");

        migrationBuilder.CreateIndex(
            name: "IX_IndexRecordings_RecordingId",
            table: "IndexRecordings",
            column: "RecordingId");
    }
}
