using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <summary>
/// Stores the compact label independently of the checkout.
/// </summary>
[DbContext(typeof(FindingsDbContext))]
[Migration("20261103220000_AddRepositoryShortName")]
public sealed class AddRepositoryShortName : Migration
{
    /// <inheritdoc/>
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>(name: "short_name", table: "epic_repositories", type: "TEXT", nullable: true);

    /// <inheritdoc/>
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn(name: "short_name", table: "epic_repositories");
}
