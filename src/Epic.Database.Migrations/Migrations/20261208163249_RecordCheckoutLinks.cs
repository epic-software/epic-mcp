using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208163249_RecordCheckoutLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "WorkspaceCheckoutLinks",
            columns: table => new
            {
                LinkId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                OrganizationId = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutName = table.Column<string>(type: "TEXT", nullable: false),
                CheckoutNameKey = table.Column<string>(type: "TEXT", nullable: false),
                Folder = table.Column<string>(type: "TEXT", nullable: false),
                RepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                RelinksExisting = table.Column<bool>(type: "INTEGER", nullable: false),
                ConnectionId = table.Column<string>(type: "TEXT", nullable: false),
                Provider = table.Column<string>(type: "TEXT", nullable: false),
                ProviderOrganization = table.Column<string>(type: "TEXT", nullable: false),
                NativeRepositoryId = table.Column<string>(type: "TEXT", nullable: false),
                CloneUrl = table.Column<string>(type: "TEXT", nullable: false),
                Locator = table.Column<string>(type: "TEXT", nullable: false),
                ShortKey = table.Column<string>(type: "TEXT", nullable: true),
                CheckoutIdentity = table.Column<string>(type: "TEXT", nullable: false),
                GitDirectoryIdentity = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WorkspaceCheckoutLinks", x => x.LinkId);
                table.ForeignKey(
                    name: "FK_WorkspaceCheckoutLinks_Workspaces_WorkspaceId_OrganizationId",
                    columns: x => new { x.WorkspaceId, x.OrganizationId },
                    principalTable: "Workspaces",
                    principalColumns: new[] { "WorkspaceId", "OrganizationId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutLinks_OrganizationId_ConnectionId_Provider_NativeRepositoryId",
            table: "WorkspaceCheckoutLinks",
            columns: new[] { "OrganizationId", "ConnectionId", "Provider", "NativeRepositoryId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutLinks_WorkspaceId_CheckoutNameKey",
            table: "WorkspaceCheckoutLinks",
            columns: new[] { "WorkspaceId", "CheckoutNameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceCheckoutLinks_WorkspaceId_OrganizationId",
            table: "WorkspaceCheckoutLinks",
            columns: new[] { "WorkspaceId", "OrganizationId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        throw new NotSupportedException("Downgrading would discard checkout link recovery records.");
    }
}
