using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261214210252_PageDossiersByIndex : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexDossiers_WorkspaceId_IndexKey",
            table: "IndexDossiers");

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossiers_WorkspaceId_IndexKey_PublicId",
            table: "IndexDossiers",
            columns: new[] { "WorkspaceId", "IndexKey", "PublicId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_IndexDossiers_WorkspaceId_IndexKey_PublicId",
            table: "IndexDossiers");

        migrationBuilder.CreateIndex(
            name: "IX_IndexDossiers_WorkspaceId_IndexKey",
            table: "IndexDossiers",
            columns: new[] { "WorkspaceId", "IndexKey" });
    }
}
