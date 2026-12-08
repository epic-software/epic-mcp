using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208211748_RetainCheckoutProvenance : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Folder",
            table: "WorkspaceCheckoutOperations",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "LayoutIdentity",
            table: "WorkspaceCheckoutOperations",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "GitConfiguration",
            table: "WorkspaceCheckoutLinks",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Folder",
            table: "WorkspaceCheckoutOperations");

        migrationBuilder.DropColumn(
            name: "LayoutIdentity",
            table: "WorkspaceCheckoutOperations");

        migrationBuilder.DropColumn(
            name: "GitConfiguration",
            table: "WorkspaceCheckoutLinks");
    }
}
