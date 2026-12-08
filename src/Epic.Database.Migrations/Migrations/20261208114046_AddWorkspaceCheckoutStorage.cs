using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208114046_AddWorkspaceCheckoutStorage : Migration
{
    /// <summary>
    /// Lets workspaces store a managed root folder and share checkout operation state across hosts.
    /// </summary>
    /// <remarks>
    /// Existing checkouts keep their paths and workspaces start without folders. Operations were held
    /// in host memory, so the shared table starts empty.
    /// </remarks>
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Folder",
            table: "Workspaces",
            type: "TEXT",
            nullable: true);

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
        throw new NotSupportedException("The workspace checkout storage migration cannot be downgraded. Restore a matching database backup.");
}
