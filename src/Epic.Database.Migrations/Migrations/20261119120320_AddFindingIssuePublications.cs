using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261119120320_AddFindingIssuePublications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => BuildIssueTable(migrationBuilder);

    internal static void BuildIssueTable(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FindingIssuePublications",
            columns: table => new
            {
                OperationKey = table.Column<string>(type: "TEXT", nullable: false),
                FindingId = table.Column<string>(type: "TEXT", nullable: false),
                RequestFingerprint = table.Column<byte[]>(type: "BLOB", nullable: false),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FindingIssuePublications", x => x.OperationKey);
                table.CheckConstraint("CK_FindingIssuePublications_Fingerprint", "length(RequestFingerprint) = 32");
                table.CheckConstraint("CK_FindingIssuePublications_Status", "Status IN ('Uncertain', 'Rejected', 'Opened')");
                table.ForeignKey(
                    name: "FK_FindingIssuePublications_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FindingIssuePublications_FindingId_Status",
            table: "FindingIssuePublications",
            columns: new[] { "FindingId", "Status" });

        migrationBuilder.CreateIndex(
            name: "IX_FindingIssuePublications_OpenedFinding",
            table: "FindingIssuePublications",
            column: "FindingId",
            unique: true,
            filter: "Status = 'Opened'");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Finding Issue migration cannot be downgraded. Restore a matching database backup.");
}
