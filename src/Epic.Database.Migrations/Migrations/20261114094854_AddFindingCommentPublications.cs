using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261114094854_AddFindingCommentPublications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FindingCommentPublications",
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
                table.PrimaryKey("PK_FindingCommentPublications", x => x.OperationKey);
                table.CheckConstraint("CK_FindingCommentPublications_Fingerprint", "length(RequestFingerprint) = 32");
                table.CheckConstraint("CK_FindingCommentPublications_Status", "Status IN ('Uncertain', 'Rejected', 'Posted')");
                table.ForeignKey(
                    name: "FK_FindingCommentPublications_Findings_FindingId",
                    column: x => x.FindingId,
                    principalTable: "Findings",
                    principalColumn: "FindingId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FindingCommentPublications_FindingId_Status",
            table: "FindingCommentPublications",
            columns: new[] { "FindingId", "Status" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FindingCommentPublications");
    }
}
