using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Infra.Sql.Migrations
{
    /// <inheritdoc />
    public partial class AddDossierExecutiveSummary : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ExecutiveSummary",
                table: "IndexDossierRevisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ExecutiveSummary",
                table: "IndexDossierRevisions");
        }
    }
}
