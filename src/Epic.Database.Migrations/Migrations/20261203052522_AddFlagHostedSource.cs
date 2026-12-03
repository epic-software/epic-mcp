using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class AddFlagHostedSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Add the check in place so the evidence and decision references keep their Flag rows.
        migrationBuilder.Sql("""
            ALTER TABLE Flags ADD COLUMN SourceHostedRepositoryJson TEXT
                CONSTRAINT CK_Flags_HostedSourceCommit CHECK (SourceHostedRepositoryJson IS NULL OR SourceCommit IS NOT NULL);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The hosted Flag source migration cannot be downgraded. Restore a matching database backup.");
}
