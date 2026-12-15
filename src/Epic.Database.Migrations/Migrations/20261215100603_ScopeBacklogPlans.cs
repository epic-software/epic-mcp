using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261215100603_ScopeBacklogPlans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // SQLite rebuilds the key. Copy the original workspace ID into both columns in the same transaction.
        migrationBuilder.RenameTable(name: "BacklogRevisions", newName: "OriginalBacklogRevisions");

        migrationBuilder.CreateTable(
            name: "BacklogRevisions",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                BacklogId = table.Column<string>(type: "TEXT", nullable: false),
                BacklogName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                OperationId = table.Column<string>(type: "TEXT", nullable: false),
                Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Actor = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                RecordedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BacklogRevisions", x => new { x.WorkspaceId, x.BacklogId, x.Sequence });
                table.ForeignKey(
                    name: "FK_BacklogRevisions_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.Sql("""
            INSERT INTO BacklogRevisions (WorkspaceId, BacklogId, Sequence, OperationId, Fingerprint, Actor, RecordedAt, Payload)
            SELECT WorkspaceId, WorkspaceId, Sequence, OperationId, Fingerprint, Actor, RecordedAt, Payload
            FROM OriginalBacklogRevisions;
            """);
        migrationBuilder.DropTable(name: "OriginalBacklogRevisions");

        migrationBuilder.CreateIndex(
            name: "IX_BacklogRevisions_WorkspaceId_OperationId",
            table: "BacklogRevisions",
            columns: new[] { "WorkspaceId", "OperationId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // A downgrade can represent only the original, unnamed history.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE RequireOriginalBacklog (Changes INTEGER CHECK (Changes = 0));
            INSERT INTO RequireOriginalBacklog SELECT COUNT(*) FROM BacklogRevisions
            WHERE BacklogId <> WorkspaceId OR BacklogName IS NOT NULL;
            DROP TABLE RequireOriginalBacklog;
            """);
        migrationBuilder.DropPrimaryKey(name: "PK_BacklogRevisions", table: "BacklogRevisions");
        migrationBuilder.DropColumn(name: "BacklogId", table: "BacklogRevisions");
        migrationBuilder.DropColumn(name: "BacklogName", table: "BacklogRevisions");
        migrationBuilder.AddPrimaryKey(
            name: "PK_BacklogRevisions",
            table: "BacklogRevisions",
            columns: new[] { "WorkspaceId", "Sequence" });
    }
}
