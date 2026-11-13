using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261112203707_AddWorkspaceContextBindings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceContextBindings",
            columns: table => new
            {
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                Authority = table.Column<string>(type: "TEXT", nullable: false),
                Scope = table.Column<string>(type: "TEXT", nullable: false),
                ExternalId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceContextBindings", x => new { x.OrganizationId, x.Authority, x.Scope, x.ExternalId });
                table.CheckConstraint("CK_WorkspaceContextBindings_Authority", "length(Authority) BETWEEN 1 AND 256");
                table.CheckConstraint("CK_WorkspaceContextBindings_ExternalId", "length(ExternalId) BETWEEN 1 AND 512");
                table.CheckConstraint("CK_WorkspaceContextBindings_Scope", "Scope IN ('thread', 'project')");
                table.ForeignKey(
                    name: "FK_WorkspaceContextBindings_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceContextBindings_WorkspaceId_OrganizationId",
            table: "WorkspaceContextBindings",
            columns: new[] { "WorkspaceId", "OrganizationId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "WorkspaceContextBindings");
    }
}
