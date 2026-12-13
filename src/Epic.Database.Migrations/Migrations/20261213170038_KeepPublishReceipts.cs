using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261213170038_KeepPublishReceipts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IndexPublishReceipts",
            columns: table => new
            {
                Plan = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                KeptAtUtc = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexPublishReceipts", x => x.Plan);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IndexPublishReceipts");
    }
}
