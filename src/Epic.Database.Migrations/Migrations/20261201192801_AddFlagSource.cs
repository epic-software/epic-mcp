using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261201192801_AddFlagSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "SourceBranch",
            table: "Flags",
            type: "TEXT",
            nullable: true);

        // Add the check in place so the migration keeps the Flag table and its dependent rows.
        migrationBuilder.Sql("""
            ALTER TABLE Flags ADD COLUMN SourceCommit TEXT
                CONSTRAINT CK_Flags_SourcePair CHECK ((SourceBranch IS NULL) = (SourceCommit IS NULL));
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Flag source migration cannot be downgraded. Restore a matching database backup.");
}
