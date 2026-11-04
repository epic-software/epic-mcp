using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>Allocates stable short numbers for retained Flags.</summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103232000_AddFlagDisplayNumbers")]
public sealed class AddFlagDisplayNumbers : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE flag_display_numbers (
            number INTEGER PRIMARY KEY AUTOINCREMENT,
            flag_id TEXT NOT NULL UNIQUE REFERENCES imported_flags(id) ON DELETE CASCADE
        );
        INSERT INTO flag_display_numbers (flag_id)
        SELECT id FROM imported_flags ORDER BY julianday(raised_at), id;
        CREATE TRIGGER assign_flag_display_number AFTER INSERT ON imported_flags
        BEGIN
            INSERT INTO flag_display_numbers (flag_id) VALUES (NEW.id);
        END;
        """);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP TRIGGER assign_flag_display_number;
        DROP TABLE flag_display_numbers;
        """);
}
