using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Labs.Findings.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261103171844_AddPullRequests : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(name: "checkout_path", table: "epic_workspace_repositories", type: "TEXT", nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "pull_request_reference",
            table: "findings",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "pull_requests",
            columns: table => new
            {
                repository_key = table.Column<string>(type: "TEXT", nullable: false),
                reference = table.Column<string>(type: "TEXT", nullable: false),
                provider = table.Column<string>(type: "TEXT", nullable: false),
                organization = table.Column<string>(type: "TEXT", nullable: false),
                native_repository_id = table.Column<string>(type: "TEXT", nullable: false),
                source_repository = table.Column<string>(type: "TEXT", nullable: true),
                number = table.Column<long>(type: "INTEGER", nullable: true),
                external_reference = table.Column<string>(type: "TEXT", nullable: true),
                source_ref_name = table.Column<string>(type: "TEXT", nullable: true),
                target_ref_name = table.Column<string>(type: "TEXT", nullable: true),
                title = table.Column<string>(type: "TEXT", nullable: true),
                status = table.Column<string>(type: "TEXT", nullable: true),
                is_draft = table.Column<bool>(type: "INTEGER", nullable: true),
                created_by = table.Column<string>(type: "TEXT", nullable: true),
                created_at_utc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                closed_at_utc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                web_url = table.Column<string>(type: "TEXT", nullable: true),
                observed_at_utc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_pull_requests", x => new { x.repository_key, x.reference });
                table.CheckConstraint("ck_pull_request_identity", "(number IS NOT NULL AND number > 0) OR (number IS NULL AND external_reference IS NOT NULL AND length(trim(external_reference)) > 0)");
            });

        migrationBuilder.CreateIndex(
            name: "IX_findings_repository_key_pull_request_reference",
            table: "findings",
            columns: new[] { "repository_key", "pull_request_reference" });

        migrationBuilder.CreateIndex(
            name: "IX_pull_requests_provider_organization_native_repository_id_reference",
            table: "pull_requests",
            columns: new[] { "provider", "organization", "native_repository_id", "reference" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_findings_pull_requests_repository_key_pull_request_reference",
            table: "findings",
            columns: new[] { "repository_key", "pull_request_reference" },
            principalTable: "pull_requests",
            principalColumns: new[] { "repository_key", "reference" },
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "checkout_path", table: "epic_workspace_repositories");

        migrationBuilder.DropForeignKey(
            name: "FK_findings_pull_requests_repository_key_pull_request_reference",
            table: "findings");

        migrationBuilder.DropTable(
            name: "pull_requests");

        migrationBuilder.DropIndex(
            name: "IX_findings_repository_key_pull_request_reference",
            table: "findings");

        migrationBuilder.DropColumn(
            name: "pull_request_reference",
            table: "findings");
    }
}
