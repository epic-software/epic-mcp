using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261207215159_AddWorkspaceFolder : Migration
{
    /// <summary>
    /// Gives every workspace a place for the folder that holds its managed repositories and worktrees.
    /// </summary>
    /// <remarks>
    /// No existing workspace has such a folder, so the column starts empty. Every checkout registered
    /// before keeps its own stored path, which goes on to win over a path derived from the folder.
    /// </remarks>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Folder",
            table: "Workspaces",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The workspace folder migration cannot be downgraded. Restore a matching database backup.");
}
