using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class AddIndexUploadReceipts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IndexUploadReceipts",
            columns: table => new
            {
                UploadId = table.Column<string>(type: "TEXT", nullable: false),
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                DocumentId = table.Column<string>(type: "TEXT", nullable: false),
                RequestHash = table.Column<string>(type: "TEXT", nullable: false),
                ReceiptJson = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexUploadReceipts", x => x.UploadId);
                table.ForeignKey(
                    name: "FK_IndexUploadReceipts_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                    columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                    principalTable: "IndexDocuments",
                    principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_IndexUploadReceipts_WorkspaceId_IndexKey_DocumentId",
            table: "IndexUploadReceipts",
            columns: new[] { "WorkspaceId", "IndexKey", "DocumentId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IndexUploadReceipts");
    }
}
