using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208101410_AddWorkspaceCheckoutOperations : Migration
{
    /// <summary>
    /// Gives the checkout operations of a workspace a table, so that every host sharing the database sees
    /// which checkout name a host works on and why a link or a clone failed.
    /// </summary>
    /// <remarks>
    /// Operations were held in the memory of each host before, so there is nothing to carry over and the
    /// table starts empty. A workspace retains one operation per checkout name key.
    /// </remarks>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceCheckoutOperations",
            columns: table => new
            {
                OperationId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutName = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutNameKey = table.Column<string>(type: "TEXT", nullable: false),
                Kind = table.Column<string>(type: "TEXT", nullable: false),
                Subject = table.Column<string>(type: "TEXT", nullable: true),
                HostId = table.Column<string>(type: "TEXT", nullable: false),
                HeartbeatUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Failure = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceCheckoutOperations", x => x.OperationId);
                table.CheckConstraint("CK_WorkspaceCheckoutOperations_Kind", "Kind IN ('Link', 'Clone', 'Change')");
                table.ForeignKey(
                    name: "FK_WorkspaceCheckoutOperations_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutOperations_WorkspaceId_CheckoutNameKey",
            table: "WorkspaceCheckoutOperations",
            columns: new[] { "WorkspaceId", "CheckoutNameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutOperations_WorkspaceId_OrganizationId",
            table: "WorkspaceCheckoutOperations",
            columns: new[] { "WorkspaceId", "OrganizationId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The AddWorkspaceCheckoutOperations migration cannot be downgraded. Restore a matching database backup.");
}
