using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class PersistWorkspaceSetupDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceSetupDrafts",
            columns: table => new
            {
                DraftId = table.Column<string>(type: "TEXT", nullable: false),
                ExpiresUtcTicks = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceSetupDrafts", x => x.DraftId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceSetupDrafts_ExpiresUtcTicks",
            table: "WorkspaceSetupDrafts",
            column: "ExpiresUtcTicks");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "WorkspaceSetupDrafts");
    }
}
