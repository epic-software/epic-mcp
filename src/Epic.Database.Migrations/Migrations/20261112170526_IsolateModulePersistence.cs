using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class IsolateModulePersistence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_ContentRevisions_Repositories_RepositoryId",
            table: "ContentRevisions");

        migrationBuilder.DropForeignKey(
            name: "FK_Indexes_Workspaces_WorkspaceId",
            table: "Indexes");

        migrationBuilder.DropForeignKey(
            name: "FK_PullRequests_Repositories_RepositoryId",
            table: "PullRequests");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddForeignKey(
            name: "FK_ContentRevisions_Repositories_RepositoryId",
            table: "ContentRevisions",
            column: "RepositoryId",
            principalTable: "Repositories",
            principalColumn: "RepositoryId",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Indexes_Workspaces_WorkspaceId",
            table: "Indexes",
            column: "WorkspaceId",
            principalTable: "Workspaces",
            principalColumn: "WorkspaceId",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_PullRequests_Repositories_RepositoryId",
            table: "PullRequests",
            column: "RepositoryId",
            principalTable: "Repositories",
            principalColumn: "RepositoryId",
            onDelete: ReferentialAction.Restrict);
    }
}
