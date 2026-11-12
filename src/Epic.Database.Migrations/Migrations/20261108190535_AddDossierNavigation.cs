using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class AddDossierNavigation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IndexDossiers",
                columns: table => new
                {
                    DossierId = table.Column<string>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                    IndexKey = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexDossiers", x => x.DossierId);
                    table.ForeignKey(
                        name: "FK_IndexDossiers_Indexes_WorkspaceId_IndexKey",
                        columns: x => new { x.WorkspaceId, x.IndexKey },
                        principalTable: "Indexes",
                        principalColumns: new[] { "WorkspaceId", "IndexKey" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexRecordings",
                columns: table => new
                {
                    RecordingId = table.Column<string>(type: "TEXT", nullable: false),
                    DossierId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexRecordings", x => x.RecordingId);
                    table.UniqueConstraint("AK_IndexRecordings_DossierId_RecordingId", x => new { x.DossierId, x.RecordingId });
                    table.ForeignKey(
                        name: "FK_IndexRecordings_IndexDossiers_DossierId",
                        column: x => x.DossierId,
                        principalTable: "IndexDossiers",
                        principalColumn: "DossierId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexStatementRevisions",
                columns: table => new
                {
                    DossierId = table.Column<string>(type: "TEXT", nullable: false),
                    StatementRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    StatementId = table.Column<string>(type: "TEXT", nullable: false),
                    Markdown = table.Column<string>(type: "TEXT", nullable: false),
                    Sources = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexStatementRevisions", x => new { x.DossierId, x.StatementRevisionId });
                    table.ForeignKey(
                        name: "FK_IndexStatementRevisions_IndexDossiers_DossierId",
                        column: x => x.DossierId,
                        principalTable: "IndexDossiers",
                        principalColumn: "DossierId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexRecordingRevisions",
                columns: table => new
                {
                    DossierId = table.Column<string>(type: "TEXT", nullable: false),
                    RecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    RecordingId = table.Column<string>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    Markdown = table.Column<string>(type: "TEXT", nullable: false),
                    Embeds = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexRecordingRevisions", x => new { x.DossierId, x.RecordingRevisionId });
                    table.ForeignKey(
                        name: "FK_IndexRecordingRevisions_IndexRecordings_DossierId_RecordingId",
                        columns: x => new { x.DossierId, x.RecordingId },
                        principalTable: "IndexRecordings",
                        principalColumns: new[] { "DossierId", "RecordingId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexDossierRevisions",
                columns: table => new
                {
                    RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    DossierId = table.Column<string>(type: "TEXT", nullable: false),
                    MainRecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    RequestHash = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexDossierRevisions", x => x.RevisionId);
                    table.UniqueConstraint("AK_IndexDossierRevisions_DossierId_RevisionId", x => new { x.DossierId, x.RevisionId });
                    table.ForeignKey(
                        name: "FK_IndexDossierRevisions_IndexDossiers_DossierId",
                        column: x => x.DossierId,
                        principalTable: "IndexDossiers",
                        principalColumn: "DossierId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IndexDossierRevisions_IndexRecordingRevisions_DossierId_MainRecordingRevisionId",
                        columns: x => new { x.DossierId, x.MainRecordingRevisionId },
                        principalTable: "IndexRecordingRevisions",
                        principalColumns: new[] { "DossierId", "RecordingRevisionId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexDossierPageLinks",
                columns: table => new
                {
                    RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    Position = table.Column<int>(type: "INTEGER", nullable: false),
                    DossierId = table.Column<string>(type: "TEXT", nullable: false),
                    RecordingRevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    WhenToRead = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexDossierPageLinks", x => new { x.RevisionId, x.Position });
                    table.ForeignKey(
                        name: "FK_IndexDossierPageLinks_IndexDossierRevisions_DossierId_RevisionId",
                        columns: x => new { x.DossierId, x.RevisionId },
                        principalTable: "IndexDossierRevisions",
                        principalColumns: new[] { "DossierId", "RevisionId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IndexDossierPageLinks_IndexRecordingRevisions_DossierId_RecordingRevisionId",
                        columns: x => new { x.DossierId, x.RecordingRevisionId },
                        principalTable: "IndexRecordingRevisions",
                        principalColumns: new[] { "DossierId", "RecordingRevisionId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "IndexDossierSources",
                columns: table => new
                {
                    RevisionId = table.Column<string>(type: "TEXT", nullable: false),
                    WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                    IndexKey = table.Column<string>(type: "TEXT", nullable: false),
                    DocumentId = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IndexDossierSources", x => new { x.RevisionId, x.WorkspaceId, x.IndexKey, x.DocumentId });
                    table.ForeignKey(
                        name: "FK_IndexDossierSources_IndexDocuments_WorkspaceId_IndexKey_DocumentId",
                        columns: x => new { x.WorkspaceId, x.IndexKey, x.DocumentId },
                        principalTable: "IndexDocuments",
                        principalColumns: new[] { "WorkspaceId", "IndexKey", "DocumentId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_IndexDossierSources_IndexDossierRevisions_RevisionId",
                        column: x => x.RevisionId,
                        principalTable: "IndexDossierRevisions",
                        principalColumn: "RevisionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierPageLinks_DossierId_RecordingRevisionId",
                table: "IndexDossierPageLinks",
                columns: new[] { "DossierId", "RecordingRevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierPageLinks_DossierId_RevisionId",
                table: "IndexDossierPageLinks",
                columns: new[] { "DossierId", "RevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierPageLinks_RevisionId_RecordingRevisionId",
                table: "IndexDossierPageLinks",
                columns: new[] { "RevisionId", "RecordingRevisionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierRevisions_DossierId_MainRecordingRevisionId",
                table: "IndexDossierRevisions",
                columns: new[] { "DossierId", "MainRecordingRevisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierRevisions_DossierId_Sequence",
                table: "IndexDossierRevisions",
                columns: new[] { "DossierId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossiers_WorkspaceId_IndexKey",
                table: "IndexDossiers",
                columns: new[] { "WorkspaceId", "IndexKey" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexDossierSources_WorkspaceId_IndexKey_DocumentId",
                table: "IndexDossierSources",
                columns: new[] { "WorkspaceId", "IndexKey", "DocumentId" });

            migrationBuilder.CreateIndex(
                name: "IX_IndexRecordingRevisions_DossierId_RecordingId",
                table: "IndexRecordingRevisions",
                columns: new[] { "DossierId", "RecordingId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IndexDossierPageLinks");

            migrationBuilder.DropTable(
                name: "IndexDossierSources");

            migrationBuilder.DropTable(
                name: "IndexStatementRevisions");

            migrationBuilder.DropTable(
                name: "IndexDossierRevisions");

            migrationBuilder.DropTable(
                name: "IndexRecordingRevisions");

            migrationBuilder.DropTable(
                name: "IndexRecordings");

            migrationBuilder.DropTable(
                name: "IndexDossiers");
        }
    }
}
