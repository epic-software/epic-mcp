using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261112022509_AddSettingsDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PullRequests_RepositoryId_ProviderPrKey_ProviderRepositoryKey",
            table: "PullRequests");

        // Native removal keeps this migration transactional instead of rebuilding the referenced table.
        migrationBuilder.Sql("ALTER TABLE PullRequests DROP COLUMN ProviderRepositoryKey;");

        migrationBuilder.CreateTable(
            name: "SettingsDocuments",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SettingsDocuments", x => x.OwnerId);
                table.CheckConstraint("CK_SettingsDocuments_Json", "json_valid(Json)");
            });

        // Preserve provider preferences before removing their former singleton table.
        migrationBuilder.Sql("""
            INSERT INTO SettingsDocuments (OwnerId, Json)
            SELECT 'connector.ado', json_object(
                'azureDevOpsOrganizationUrl', AzureDevOpsOrganizationUrl,
                'azureDevOpsCommentWritingStyle', AzureDevOpsCommentWritingStyle)
            FROM Settings WHERE Id = 1;
            """);
        migrationBuilder.DropTable(name: "Settings");

        migrationBuilder.CreateIndex(
            name: "IX_PullRequests_RepositoryId_ProviderPrKey_Provider_ProviderOrganization_NativeRepositoryId",
            table: "PullRequests",
            columns: new[] { "RepositoryId", "ProviderPrKey", "Provider", "ProviderOrganization", "NativeRepositoryId" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_PullRequests_RepositoryId_ProviderPrKey_Provider_ProviderOrganization_NativeRepositoryId",
            table: "PullRequests");

        migrationBuilder.Sql("""
            ALTER TABLE PullRequests ADD COLUMN ProviderRepositoryKey TEXT
            GENERATED ALWAYS AS (json_array(Provider, ProviderOrganization, NativeRepositoryId)) VIRTUAL NOT NULL;
            """);

        migrationBuilder.CreateTable(
            name: "Settings",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                AzureDevOpsCommentWritingStyle = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                AzureDevOpsOrganizationUrl = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Settings", x => x.Id);
                table.CheckConstraint("CK_Settings_CommentWritingStyleLength", "length(AzureDevOpsCommentWritingStyle) <= 1000");
                table.CheckConstraint("CK_Settings_Singleton", "Id = 1");
            });

        migrationBuilder.InsertData(
            table: "Settings",
            columns: new[] { "Id", "AzureDevOpsCommentWritingStyle", "AzureDevOpsOrganizationUrl" },
            values: new object[] { 1, "", null });

        migrationBuilder.Sql("""
            UPDATE Settings SET
                AzureDevOpsOrganizationUrl = (SELECT json_extract(Json, '$.azureDevOpsOrganizationUrl') FROM SettingsDocuments WHERE OwnerId = 'connector.ado'),
                AzureDevOpsCommentWritingStyle = (SELECT json_extract(Json, '$.azureDevOpsCommentWritingStyle') FROM SettingsDocuments WHERE OwnerId = 'connector.ado')
            WHERE Id = 1 AND EXISTS (SELECT 1 FROM SettingsDocuments WHERE OwnerId = 'connector.ado');
            """);
        migrationBuilder.DropTable(name: "SettingsDocuments");

        migrationBuilder.CreateIndex(
            name: "IX_PullRequests_RepositoryId_ProviderPrKey_ProviderRepositoryKey",
            table: "PullRequests",
            columns: new[] { "RepositoryId", "ProviderPrKey", "ProviderRepositoryKey" },
            unique: true);
    }
}
