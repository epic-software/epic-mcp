using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>
/// Allocates stable public numbers without changing retained Finding identities.
/// </summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103230000_AddFindingDisplayNumbers")]
public sealed class AddFindingDisplayNumbers : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE finding_display_numbers (
            number INTEGER PRIMARY KEY AUTOINCREMENT,
            finding_id TEXT NOT NULL UNIQUE REFERENCES findings(finding_id) ON DELETE CASCADE
        );
        INSERT INTO finding_display_numbers (finding_id)
        SELECT finding_id FROM findings ORDER BY created_utc_ticks, finding_id;
        CREATE TRIGGER assign_finding_display_number AFTER INSERT ON findings
        BEGIN
            INSERT INTO finding_display_numbers (finding_id) VALUES (NEW.finding_id);
        END;
        """);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER assign_finding_display_number;
        DROP TABLE finding_display_numbers;
        """);
}
