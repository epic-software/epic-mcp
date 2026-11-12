using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class AddIndexProjectWorkspaceAndPageHierarchy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ParentPageId",
                table: "IndexDossierPageLinks",
                type: "TEXT",
                nullable: true);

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
                name: "IX_IndexDossierPageLinks_DossierId_ParentPageId",
                table: "IndexDossierPageLinks",
                columns: new[] { "DossierId", "ParentPageId" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexProjectWorkspaces_WorkspaceId",
                table: "IndexProjectWorkspaces",
                column: "WorkspaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_IndexDossierPageLinks_IndexRecordings_DossierId_ParentPageId",
                table: "IndexDossierPageLinks",
                columns: new[] { "DossierId", "ParentPageId" },
                principalTable: "IndexRecordings",
                principalColumns: new[] { "DossierId", "RecordingId" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_IndexDossierPageLinks_IndexRecordings_DossierId_ParentPageId",
                table: "IndexDossierPageLinks");

            migrationBuilder.DropTable(
                name: "IndexProjectWorkspaces");

            migrationBuilder.DropIndex(
                name: "IX_IndexDossierPageLinks_DossierId_ParentPageId",
                table: "IndexDossierPageLinks");

            migrationBuilder.DropColumn(
                name: "ParentPageId",
                table: "IndexDossierPageLinks");
        }
    }
}
