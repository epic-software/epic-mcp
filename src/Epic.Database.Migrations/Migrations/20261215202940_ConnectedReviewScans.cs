using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261215202940_ConnectedReviewScans : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReviewScans",
            columns: table => new
            {
                ScanId = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                Scope = table.Column<string>(type: "TEXT", nullable: false),
                Queued = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReviewScans", x => new { x.ScanId, x.Sequence });
            });

        migrationBuilder.CreateTable(
            name: "ReviewScanFlags",
            columns: table => new
            {
                ScanId = table.Column<string>(type: "TEXT", nullable: false),
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReviewScanFlags", x => new { x.ScanId, x.FlagId });
                table.ForeignKey(
                    name: "FK_ReviewScanFlags_ReviewScans_ScanId_Sequence",
                    columns: x => new { x.ScanId, x.Sequence },
                    principalTable: "ReviewScans",
                    principalColumns: new[] { "ScanId", "Sequence" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ReviewVerificationRuns",
            columns: table => new
            {
                ScanId = table.Column<string>(type: "TEXT", nullable: false),
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                Head = table.Column<string>(type: "TEXT", nullable: false),
                Branch = table.Column<string>(type: "TEXT", nullable: false),
                Actor = table.Column<string>(type: "TEXT", nullable: false),
                Model = table.Column<string>(type: "TEXT", nullable: false),
                Finished = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReviewVerificationRuns", x => new { x.ScanId, x.FlagId });
                table.ForeignKey(
                    name: "FK_ReviewVerificationRuns_ReviewScanFlags_ScanId_FlagId",
                    columns: x => new { x.ScanId, x.FlagId },
                    principalTable: "ReviewScanFlags",
                    principalColumns: new[] { "ScanId", "FlagId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ReviewScanFindings",
            columns: table => new
            {
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                ScanId = table.Column<string>(type: "TEXT", nullable: false),
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReviewScanFindings", x => x.FindingId);
                table.ForeignKey(
                    name: "FK_ReviewScanFindings_ReviewVerificationRuns_ScanId_FlagId",
                    columns: x => new { x.ScanId, x.FlagId },
                    principalTable: "ReviewVerificationRuns",
                    principalColumns: new[] { "ScanId", "FlagId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReviewScanFindings_ScanId_FlagId",
            table: "ReviewScanFindings",
            columns: new[] { "ScanId", "FlagId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReviewScanFlags_ScanId_Sequence",
            table: "ReviewScanFlags",
            columns: new[] { "ScanId", "Sequence" });

        migrationBuilder.CreateIndex(
            name: "IX_ReviewScans_Scope_Queued",
            table: "ReviewScans",
            columns: new[] { "Scope", "Queued" });

        migrationBuilder.CreateIndex(
            name: "IX_ReviewVerificationRuns_ScanId",
            table: "ReviewVerificationRuns",
            column: "ScanId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReviewScanFindings");

        migrationBuilder.DropTable(
            name: "ReviewVerificationRuns");

        migrationBuilder.DropTable(
            name: "ReviewScanFlags");

        migrationBuilder.DropTable(
            name: "ReviewScans");
    }
}
