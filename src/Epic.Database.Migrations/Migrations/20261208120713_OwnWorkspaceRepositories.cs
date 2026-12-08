using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208120713_OwnWorkspaceRepositories : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Refuse ambiguous data before adding the column so a failed upgrade can be retried.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE RepositoryOwnershipUpgrade (KnownOwner INTEGER CONSTRAINT CK_RepositoryOwnershipUpgrade_KnownOwner CHECK (KnownOwner = 1));
            INSERT INTO RepositoryOwnershipUpgrade (KnownOwner)
            SELECT 0 FROM Repositories AS repository
            WHERE NOT EXISTS (
                SELECT 1 FROM WorkspaceRepositories AS checkout
                WHERE checkout.RepositoryId = repository.RepositoryId
                    AND checkout.OrganizationId = repository.OrganizationId
            ) LIMIT 1;
            DROP TABLE RepositoryOwnershipUpgrade;
            """);

        migrationBuilder.AddColumn<string>(
            name: "OwnerWorkspaceId",
            table: "Repositories",
            type: "TEXT",
            nullable: true);

        // A registered checkout is the only evidence this schema has of workspace ownership.
        // A retained repository without that evidence fails the new required owner constraint.
        migrationBuilder.Sql("""
            UPDATE Repositories
            SET OwnerWorkspaceId = (
                SELECT checkout.WorkspaceId
                FROM WorkspaceRepositories AS checkout
                WHERE checkout.RepositoryId = Repositories.RepositoryId
                    AND checkout.OrganizationId = Repositories.OrganizationId
            );
            """);

        // EF copies the dependent table before replacing its principal table. SQLite needs a
        // matching unique key during that copy. The index disappears with the old principal table.
        migrationBuilder.Sql("""
            CREATE UNIQUE INDEX IX_Repositories_OwnerUpgrade
            ON Repositories (RepositoryId, OrganizationId, OwnerWorkspaceId);
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_WorkspaceRepositories_Repositories_RepositoryId_OrganizationId",
            table: "WorkspaceRepositories");

        migrationBuilder.DropIndex(
            name: "IX_WorkspaceRepositories_RepositoryId_OrganizationId",
            table: "WorkspaceRepositories");

        migrationBuilder.AlterColumn<string>(
            name: "OwnerWorkspaceId",
            table: "Repositories",
            type: "TEXT",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "AK_Repositories_RepositoryId_OrganizationId_OwnerWorkspaceId",
            table: "Repositories",
            columns: new[] { "RepositoryId", "OrganizationId", "OwnerWorkspaceId" });

        migrationBuilder.CreateIndex(
            name: "IX_WorkspaceRepositories_RepositoryId_OrganizationId_WorkspaceId",
            table: "WorkspaceRepositories",
            columns: new[] { "RepositoryId", "OrganizationId", "WorkspaceId" });

        migrationBuilder.CreateIndex(
            name: "IX_Repositories_OwnerWorkspaceId_OrganizationId",
            table: "Repositories",
            columns: new[] { "OwnerWorkspaceId", "OrganizationId" });

        migrationBuilder.AddForeignKey(
            name: "FK_Repositories_Workspaces_OwnerWorkspaceId_OrganizationId",
            table: "Repositories",
            columns: new[] { "OwnerWorkspaceId", "OrganizationId" },
            principalTable: "Workspaces",
            principalColumns: new[] { "WorkspaceId", "OrganizationId" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_WorkspaceRepositories_Repositories_RepositoryId_OrganizationId_WorkspaceId",
            table: "WorkspaceRepositories",
            columns: new[] { "RepositoryId", "OrganizationId", "WorkspaceId" },
            principalTable: "Repositories",
            principalColumns: new[] { "RepositoryId", "OrganizationId", "OwnerWorkspaceId" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Repository ownership cannot be downgraded. Restore a matching database backup.");
}
