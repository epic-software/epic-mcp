using Epic.Database.Maintenance;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Migrations.Migrations;

/// <summary>
/// Adds workspace deletion recovery and fences scoped writers while checkouts are staged.
/// </summary>
[DbContext(typeof(EpicDbContext))]
[Migration("20261210160000_DeleteWorkspaces")]
public sealed class DeleteWorkspaces : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceDeletionOperations",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                OperationId = table.Column<string>(type: "TEXT", nullable: false),
                Folder = table.Column<string>(type: "TEXT", nullable: true),
                LayoutIdentity = table.Column<string>(type: "TEXT", nullable: true),
                Moves = table.Column<string>(type: "TEXT", nullable: false),
                RequiresCheckout = table.Column<bool>(type: "INTEGER", nullable: false),
                Phase = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceDeletionOperations", row => row.WorkspaceId);
                table.CheckConstraint("CK_WorkspaceDeletionOperations_Phase", "Phase IN (0, 1, 2)");
            });
        migrationBuilder.CreateIndex("IX_WorkspaceDeletionOperations_OperationId", "WorkspaceDeletionOperations", "OperationId", unique: true);
        WorkspaceDeletionSchema.AddGuards(migrationBuilder);
    }

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        WorkspaceDeletionSchema.DropGuards(migrationBuilder);
        migrationBuilder.DropTable("WorkspaceDeletionOperations");
    }
}
