using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>Retains imported Flag evidence and accepted Finding links.</summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103231000_AddImportedFlags")]
public sealed class AddImportedFlags : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE imported_flags (
            id TEXT NOT NULL PRIMARY KEY,
            repository_key TEXT NOT NULL,
            pull_request_reference TEXT NOT NULL,
            status TEXT NOT NULL CHECK (status IN ('Raised', 'Accepted', 'Dismissed')),
            title TEXT NOT NULL,
            description TEXT NOT NULL,
            severity TEXT NOT NULL,
            raised_by TEXT NOT NULL,
            raised_at TEXT NOT NULL,
            updated_at TEXT NOT NULL,
            decided_at TEXT,
            finding_id TEXT UNIQUE REFERENCES findings(finding_id),
            evidence_json TEXT NOT NULL,
            source_json TEXT NOT NULL,
            report_bytes BLOB NOT NULL,
            CHECK ((status = 'Accepted') = (finding_id IS NOT NULL)),
            FOREIGN KEY (repository_key, pull_request_reference) REFERENCES pull_requests(repository_key, reference)
        );
        """);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE imported_flags;");
}
