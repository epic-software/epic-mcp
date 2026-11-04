using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Infra.Sql.Migrations;

/// <summary>Installs the shared SQLite schema and initial Workspace model atomically.</summary>
public partial class _20261104070201_InitialEpicSchema : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "content_revisions",
            columns: table => new
            {
                repository_key = table.Column<string>(type: "TEXT", nullable: false),
                revision_id = table.Column<string>(type: "TEXT", nullable: false),
                evidence_schema_version = table.Column<int>(type: "INTEGER", nullable: false),
                title = table.Column<string>(type: "TEXT", nullable: false),
                short_description = table.Column<string>(type: "TEXT", nullable: false),
                severity = table.Column<string>(type: "TEXT", nullable: false),
                evidence_payload_json = table.Column<byte[]>(type: "BLOB", nullable: false),
                report_bytes = table.Column<byte[]>(type: "BLOB", nullable: false),
                block_metadata = table.Column<string>(type: "TEXT", nullable: true),
                digest_sha256 = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_content_revisions", x => new { x.repository_key, x.revision_id });
                table.CheckConstraint("ck_revision_digest", "length(digest_sha256) = 64 AND digest_sha256 NOT GLOB '*[^0-9a-f]*'");
                table.CheckConstraint("ck_revision_schema", "evidence_schema_version > 0");
            });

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

        migrationBuilder.CreateTable(
            name: "findings",
            columns: table => new
            {
                finding_id = table.Column<string>(type: "TEXT", nullable: false),
                owner_reference = table.Column<string>(type: "TEXT", nullable: false),
                pull_request_reference = table.Column<string>(type: "TEXT", nullable: true),
                repository_key = table.Column<string>(type: "TEXT", nullable: false),
                origin_kind = table.Column<string>(type: "TEXT", nullable: false),
                source_flag_id = table.Column<string>(type: "TEXT", nullable: true),
                initial_revision_id = table.Column<string>(type: "TEXT", nullable: false),
                current_revision_id = table.Column<string>(type: "TEXT", nullable: false),
                created_utc_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                created_offset_minutes = table.Column<short>(type: "INTEGER", nullable: false),
                updated_utc_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                updated_offset_minutes = table.Column<short>(type: "INTEGER", nullable: false),
                version = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_findings", x => x.finding_id);
                table.CheckConstraint("ck_finding_chronology", "updated_utc_ticks >= created_utc_ticks");
                table.CheckConstraint("ck_finding_offsets", "created_offset_minutes BETWEEN -840 AND 840 AND updated_offset_minutes BETWEEN -840 AND 840");
                table.CheckConstraint("ck_finding_origin", "(origin_kind = 'direct' AND source_flag_id IS NULL) OR (origin_kind = 'accepted_flag' AND source_flag_id IS NOT NULL)");
                table.CheckConstraint("ck_finding_version", "version >= 0");
                table.ForeignKey(
                    name: "FK_findings_content_revisions_repository_key_current_revision_id",
                    columns: x => new { x.repository_key, x.current_revision_id },
                    principalTable: "content_revisions",
                    principalColumns: new[] { "repository_key", "revision_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_findings_content_revisions_repository_key_initial_revision_id",
                    columns: x => new { x.repository_key, x.initial_revision_id },
                    principalTable: "content_revisions",
                    principalColumns: new[] { "repository_key", "revision_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_findings_pull_requests_repository_key_pull_request_reference",
                    columns: x => new { x.repository_key, x.pull_request_reference },
                    principalTable: "pull_requests",
                    principalColumns: new[] { "repository_key", "reference" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "finding_notes",
            columns: table => new
            {
                finding_id = table.Column<string>(type: "TEXT", nullable: false),
                ordinal = table.Column<int>(type: "INTEGER", nullable: false),
                note_id = table.Column<string>(type: "TEXT", nullable: false),
                body = table.Column<string>(type: "TEXT", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                placement_json = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_finding_notes", x => new { x.finding_id, x.ordinal });
                table.CheckConstraint("ck_note_ordinal", "ordinal >= 0");
                table.ForeignKey(
                    name: "FK_finding_notes_findings_finding_id",
                    column: x => x.finding_id,
                    principalTable: "findings",
                    principalColumn: "finding_id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "finding_registration_receipts",
            columns: table => new
            {
                operation_key = table.Column<string>(type: "TEXT", nullable: false),
                request_fingerprint = table.Column<byte[]>(type: "BLOB", nullable: false),
                finding_id = table.Column<string>(type: "TEXT", nullable: false),
                committed_utc_ticks = table.Column<long>(type: "INTEGER", nullable: false),
                committed_offset_minutes = table.Column<short>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_finding_registration_receipts", x => x.operation_key);
                table.CheckConstraint("ck_receipt_fingerprint", "length(request_fingerprint) = 32");
                table.ForeignKey(
                    name: "FK_finding_registration_receipts_findings_finding_id",
                    column: x => x.finding_id,
                    principalTable: "findings",
                    principalColumn: "finding_id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_finding_notes_finding_id_note_id",
            table: "finding_notes",
            columns: new[] { "finding_id", "note_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_finding_registration_receipts_finding_id",
            table: "finding_registration_receipts",
            column: "finding_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_findings_created_utc_ticks_finding_id",
            table: "findings",
            columns: new[] { "created_utc_ticks", "finding_id" },
            descending: new[] { true, false });

        migrationBuilder.CreateIndex(
            name: "IX_findings_repository_key_current_revision_id",
            table: "findings",
            columns: new[] { "repository_key", "current_revision_id" });

        migrationBuilder.CreateIndex(
            name: "IX_findings_repository_key_initial_revision_id",
            table: "findings",
            columns: new[] { "repository_key", "initial_revision_id" });

        migrationBuilder.CreateIndex(
            name: "IX_findings_repository_key_pull_request_reference",
            table: "findings",
            columns: new[] { "repository_key", "pull_request_reference" });

        migrationBuilder.CreateIndex(
            name: "IX_findings_updated_utc_ticks_finding_id",
            table: "findings",
            columns: new[] { "updated_utc_ticks", "finding_id" });

        migrationBuilder.CreateIndex(
            name: "IX_pull_requests_provider_organization_native_repository_id_reference",
            table: "pull_requests",
            columns: new[] { "provider", "organization", "native_repository_id", "reference" },
            unique: true);

        migrationBuilder.Sql(ReadScript("InitialReview"));
        migrationBuilder.Sql(ReadScript("InitialWorkspace"));
        migrationBuilder.Sql(ReadScript("InitialIndex"));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TABLE index_summary_requests;
            DROP TABLE index_documents;
            DROP TABLE index_folders;
            DROP TABLE index_catalog;
            DROP TABLE concept_field;
            DROP TABLE concept_relationship;
            DROP TABLE concept;
            DROP TABLE bounded_context;
            DROP TRIGGER assign_flag_display_number;
            DROP TRIGGER assign_finding_display_number;
            DROP TABLE flag_review_decisions;
            DROP TABLE flag_display_numbers;
            DROP TABLE imported_flags;
            DROP TABLE finding_display_numbers;
            DROP TABLE epic_repository_remotes;
            DROP TABLE epic_provider_connections;
            DROP TABLE epic_workspace_repositories;
            DROP TABLE epic_repositories;
            DROP TABLE epic_workspaces;
            """);

        migrationBuilder.DropTable(
            name: "finding_notes");

        migrationBuilder.DropTable(
            name: "finding_registration_receipts");

        migrationBuilder.DropTable(
            name: "findings");

        migrationBuilder.DropTable(
            name: "content_revisions");

        migrationBuilder.DropTable(
            name: "pull_requests");
    }

    private static string ReadScript(string name)
    {
        using var stream = typeof(_20261104070201_InitialEpicSchema).Assembly
            .GetManifestResourceStream($"Epic.Infra.Sql.Migrations.{name}.sql")
            ?? throw new InvalidOperationException($"Missing embedded SQLite migration script {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
