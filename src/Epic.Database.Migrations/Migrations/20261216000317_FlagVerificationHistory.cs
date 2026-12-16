using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261216000317_FlagVerificationHistory : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // SQLite checks the parent key while rebuilding the child. Build the new pair in dependency order.
        migrationBuilder.Sql("""
            CREATE TABLE NewReviewRuns (
                ScanId TEXT NOT NULL, FlagId TEXT NOT NULL, RequestId TEXT NOT NULL,
                Head TEXT NOT NULL, Branch TEXT NOT NULL, Actor TEXT NOT NULL, Model TEXT NOT NULL,
                Finished INTEGER NOT NULL, Payload TEXT NOT NULL,
                PRIMARY KEY (ScanId, FlagId, RequestId),
                FOREIGN KEY (ScanId, FlagId) REFERENCES ReviewScanFlags (ScanId, FlagId) ON DELETE CASCADE
            );
            INSERT INTO NewReviewRuns
                SELECT ScanId, FlagId, '00000000-0000-0000-0000-000000000000', Head, Branch, Actor, Model, Finished, Payload
                FROM ReviewVerificationRuns;
            CREATE TABLE NewReviewFindings (
                FindingId TEXT NOT NULL PRIMARY KEY, ScanId TEXT NOT NULL, FlagId TEXT NOT NULL,
                Payload TEXT NOT NULL, RequestId TEXT NOT NULL,
                FOREIGN KEY (ScanId, FlagId, RequestId) REFERENCES NewReviewRuns (ScanId, FlagId, RequestId) ON DELETE CASCADE
            );
            INSERT INTO NewReviewFindings
                SELECT FindingId, ScanId, FlagId, Payload, '00000000-0000-0000-0000-000000000000' FROM ReviewScanFindings;
            DROP TABLE ReviewScanFindings;
            DROP TABLE ReviewVerificationRuns;
            ALTER TABLE NewReviewRuns RENAME TO ReviewVerificationRuns;
            ALTER TABLE NewReviewFindings RENAME TO ReviewScanFindings;
            CREATE UNIQUE INDEX IX_ReviewScanFindings_ScanId_FlagId ON ReviewScanFindings (ScanId, FlagId);
            """);

        migrationBuilder.CreateTable(
            name: "ReviewFlagActions",
            columns: table => new
            {
                ScanId = table.Column<string>(type: "TEXT", nullable: false),
                RequestId = table.Column<string>(type: "TEXT", nullable: false),
                FlagId = table.Column<string>(type: "TEXT", nullable: false),
                Revision = table.Column<string>(type: "TEXT", nullable: false),
                Actor = table.Column<string>(type: "TEXT", nullable: false),
                Outcome = table.Column<string>(type: "TEXT", nullable: false),
                At = table.Column<long>(type: "INTEGER", nullable: false),
                Payload = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReviewFlagActions", x => new { x.ScanId, x.RequestId });
                table.ForeignKey(
                    name: "FK_ReviewFlagActions_ReviewScanFlags_ScanId_FlagId",
                    columns: x => new { x.ScanId, x.FlagId },
                    principalTable: "ReviewScanFlags",
                    principalColumns: new[] { "ScanId", "FlagId" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ReviewScanFindings_ScanId_FlagId_RequestId",
            table: "ReviewScanFindings",
            columns: new[] { "ScanId", "FlagId", "RequestId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ReviewFlagActions_ScanId_FlagId",
            table: "ReviewFlagActions",
            columns: new[] { "ScanId", "FlagId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Only single-proof databases can roll back without losing local audit history.
        migrationBuilder.Sql("""
            CREATE TEMP TABLE ReviewDowngradeGuard (
                Records INTEGER NOT NULL CONSTRAINT CannotDiscardFlagHistory CHECK (Records = 0)
            );
            INSERT INTO ReviewDowngradeGuard SELECT COUNT(*) FROM ReviewFlagActions;
            INSERT INTO ReviewDowngradeGuard SELECT COUNT(*) FROM ReviewVerificationRuns
                WHERE RequestId <> '00000000-0000-0000-0000-000000000000';
            DROP TABLE ReviewDowngradeGuard;
            DROP TABLE ReviewFlagActions;
            CREATE TABLE PriorReviewRuns (
                ScanId TEXT NOT NULL, FlagId TEXT NOT NULL, Head TEXT NOT NULL, Branch TEXT NOT NULL,
                Actor TEXT NOT NULL, Model TEXT NOT NULL, Finished INTEGER NOT NULL, Payload TEXT NOT NULL,
                PRIMARY KEY (ScanId, FlagId),
                FOREIGN KEY (ScanId, FlagId) REFERENCES ReviewScanFlags (ScanId, FlagId) ON DELETE CASCADE
            );
            INSERT INTO PriorReviewRuns
                SELECT ScanId, FlagId, Head, Branch, Actor, Model, Finished, Payload FROM ReviewVerificationRuns;
            CREATE TABLE PriorReviewFindings (
                FindingId TEXT NOT NULL PRIMARY KEY, ScanId TEXT NOT NULL, FlagId TEXT NOT NULL, Payload TEXT NOT NULL,
                FOREIGN KEY (ScanId, FlagId) REFERENCES PriorReviewRuns (ScanId, FlagId) ON DELETE CASCADE
            );
            INSERT INTO PriorReviewFindings SELECT FindingId, ScanId, FlagId, Payload FROM ReviewScanFindings;
            DROP TABLE ReviewScanFindings;
            DROP TABLE ReviewVerificationRuns;
            ALTER TABLE PriorReviewRuns RENAME TO ReviewVerificationRuns;
            ALTER TABLE PriorReviewFindings RENAME TO ReviewScanFindings;
            CREATE UNIQUE INDEX IX_ReviewVerificationRuns_ScanId ON ReviewVerificationRuns (ScanId);
            CREATE UNIQUE INDEX IX_ReviewScanFindings_ScanId_FlagId ON ReviewScanFindings (ScanId, FlagId);
            """);
    }
}
