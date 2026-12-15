using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261214235333_CreateBacklog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BacklogRevisions",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                OperationId = table.Column<string>(type: "TEXT", nullable: false),
                Fingerprint = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                Actor = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                RecordedAt = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BacklogRevisions", x => new { x.WorkspaceId, x.Sequence });
                table.ForeignKey(
                    name: "FK_BacklogRevisions_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BacklogRevisions_WorkspaceId_OperationId",
            table: "BacklogRevisions",
            columns: new[] { "WorkspaceId", "OperationId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "BacklogRevisions");
    }
}
