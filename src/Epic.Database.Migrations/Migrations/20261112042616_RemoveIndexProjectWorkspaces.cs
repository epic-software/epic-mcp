using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261112042616_RemoveIndexProjectWorkspaces : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IndexProjectWorkspaces");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IndexProjectWorkspaces",
            columns: table => new
            {
                ProjectKey = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexProjectWorkspaces", x => x.ProjectKey);
                table.ForeignKey(
                    name: "FK_IndexProjectWorkspaces_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IndexProjectWorkspaces_WorkspaceId",
            table: "IndexProjectWorkspaces",
            column: "WorkspaceId");
    }
}
