using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208125404_RecordCheckoutDeletions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceCheckoutDeletions",
            columns: table => new
            {
                DeletionId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutName = table.Column<string>(type: "TEXT", nullable: false),
                Folder = table.Column<string>(type: "TEXT", nullable: false),
                Moves = table.Column<string>(type: "TEXT", nullable: false),
                Released = table.Column<bool>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceCheckoutDeletions", x => x.DeletionId);
                table.ForeignKey(
                    name: "FK_WorkspaceCheckoutDeletions_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutDeletions_WorkspaceId_OrganizationId",
            table: "WorkspaceCheckoutDeletions",
            columns: new[] { "WorkspaceId", "OrganizationId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Downgrading would discard checkout deletion recovery records.");
    }
}
