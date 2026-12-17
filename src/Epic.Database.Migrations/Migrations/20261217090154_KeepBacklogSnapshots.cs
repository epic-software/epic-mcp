using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261217090154_KeepBacklogSnapshots : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BacklogSnapshots",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                BacklogId = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BacklogSnapshots", x => new { x.WorkspaceId, x.BacklogId, x.Sequence });
                table.ForeignKey(
                    name: "FK_BacklogSnapshots_Workspaces_WorkspaceId",
                    column: x => x.WorkspaceId,
                    principalTable: "Workspaces",
                    principalColumn: "WorkspaceId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_BacklogRevisions_Names",
            table: "BacklogRevisions",
            columns: new[] { "WorkspaceId", "Sequence" },
            filter: "BacklogName IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_BacklogRevisions_Names",
            table: "BacklogRevisions");

        migrationBuilder.DropTable(
            name: "BacklogSnapshots");
    }
}
