using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261112061903_PersistConfigurationSpecs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ConfigurationSpecs",
            columns: table => new
            {
                OwnerId = table.Column<string>(type: "TEXT", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigurationSpecs", x => x.OwnerId);
                table.CheckConstraint("CK_ConfigurationSpecs_Json", "json_valid(Json) AND json_extract(Json, '$.id') IS OwnerId");
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ConfigurationSpecs");
    }
}
