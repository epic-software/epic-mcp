using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>Retains the actor for decisions made in Workspace.</summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103233000_AddFlagReviewDecisions")]
public sealed class AddFlagReviewDecisions : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE flag_review_decisions (
            flag_id TEXT NOT NULL PRIMARY KEY REFERENCES imported_flags(id),
            decided_by TEXT NOT NULL
        );
        """);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("DROP TABLE flag_review_decisions;");
}
