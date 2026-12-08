using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208084509_AddWorkspaceRecentSelections : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceRecentSelections",
            columns: table => new
            {
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Authority = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceRecentSelections", x => new { x.OrganizationId, x.Authority });
                table.CheckConstraint("CK_WorkspaceRecentSelections_Authority", "length(Authority) <= 256");
                table.ForeignKey(
                    name: "FK_WorkspaceRecentSelections_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceRecentSelections_WorkspaceId_OrganizationId",
            table: "WorkspaceRecentSelections",
            columns: new[] { "WorkspaceId", "OrganizationId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The recent workspace selection migration cannot be downgraded. Restore a matching database backup.");
}
