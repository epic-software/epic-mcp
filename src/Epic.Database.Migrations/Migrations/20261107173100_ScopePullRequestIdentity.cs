using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class ScopePullRequestIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PullRequests_RepositoryId_ProviderPrKey",
                table: "PullRequests");

            migrationBuilder.AddColumn<string>(
                name: "ProviderRepositoryKey",
                table: "PullRequests",
                type: "TEXT",
                nullable: false,
                computedColumnSql: "json_array(Provider, ProviderOrganization, NativeRepositoryId)",
                stored: false);

            migrationBuilder.CreateIndex(
                name: "IX_PullRequests_RepositoryId_ProviderPrKey_ProviderRepositoryKey",
                table: "PullRequests",
                columns: new[] { "RepositoryId", "ProviderPrKey", "ProviderRepositoryKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PullRequests_RepositoryId_ProviderPrKey_ProviderRepositoryKey",
                table: "PullRequests");

            migrationBuilder.DropColumn(
                name: "ProviderRepositoryKey",
                table: "PullRequests");

            migrationBuilder.CreateIndex(
                name: "IX_PullRequests_RepositoryId_ProviderPrKey",
                table: "PullRequests",
                columns: new[] { "RepositoryId", "ProviderPrKey" },
                unique: true);
        }
    }
}
