using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261213150157_RecordRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Requests",
            columns: table => new
            {
                RequestId = table.Column<string>(type: "TEXT", nullable: false),
                Type = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false),
                Fingerprint = table.Column<string>(type: "TEXT", nullable: false),
                Target = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: true),
                Outcome = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                Door = table.Column<string>(type: "TEXT", nullable: false),
                Asker = table.Column<string>(type: "TEXT", nullable: true),
                Confirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                CommittedAt = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Requests", x => x.RequestId);
                table.CheckConstraint("CK_Requests_ReceiptJson", "json_valid(ReceiptJson)");
            });

        migrationBuilder.CreateIndex(
            name: "IX_Requests_WorkspaceId_CommittedAt",
            table: "Requests",
            columns: new[] { "WorkspaceId", "CommittedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Requests");
    }
}
