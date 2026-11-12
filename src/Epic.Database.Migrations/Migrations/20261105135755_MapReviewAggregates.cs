using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class MapReviewAggregates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TEMP TABLE EpicReviewMappingGuard (Value INTEGER);
                CREATE TEMP TRIGGER EpicReviewMappingGuard_Check BEFORE INSERT ON EpicReviewMappingGuard
                WHEN EXISTS (SELECT 1 FROM ContentRevisions)
                BEGIN SELECT RAISE(ABORT, 'Review storage format changed. Prepare a fresh Epic database.'); END;
                INSERT INTO EpicReviewMappingGuard VALUES (0);
                DROP TABLE EpicReviewMappingGuard;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_Outcome",
                table: "FlagDecisions");

            migrationBuilder.DropPrimaryKey(
                name: "PK_FindingNotes",
                table: "FindingNotes");

            migrationBuilder.DropIndex(
                name: "IX_FindingNotes_FindingId_NoteId",
                table: "FindingNotes");

            migrationBuilder.DropColumn(
                name: "EvidencePayloadJson",
                table: "ContentRevisions");

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "Flags",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "DecidedBy",
                table: "FlagDecisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AcceptedRevisionJson",
                table: "FlagDecisions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OperationKey",
                table: "FlagDecisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "FlagDecisions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceFlagId",
                table: "Findings",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ContentJson",
                table: "ContentRevisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ReferenceJson",
                table: "ContentRevisions",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddPrimaryKey(
                name: "PK_FindingNotes",
                table: "FindingNotes",
                columns: new[] { "FindingId", "NoteId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions",
                sql: "length(trim(DecidedBy)) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_Outcome",
                table: "FlagDecisions",
                sql: "(Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL) OR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_FindingNotes_FindingId_Ordinal",
                table: "FindingNotes",
                columns: new[] { "FindingId", "Ordinal" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE TEMP TABLE EpicReviewMappingGuard (Value INTEGER);
                CREATE TEMP TRIGGER EpicReviewMappingGuard_Check BEFORE INSERT ON EpicReviewMappingGuard
                WHEN EXISTS (SELECT 1 FROM ContentRevisions)
                BEGIN SELECT RAISE(ABORT, 'Review storage format changed. Prepare a fresh Epic database.'); END;
                INSERT INTO EpicReviewMappingGuard VALUES (0);
                DROP TABLE EpicReviewMappingGuard;
                """);

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_Outcome",
                table: "FlagDecisions");

            migrationBuilder.DropPrimaryKey(
                name: "PK_FindingNotes",
                table: "FindingNotes");

            migrationBuilder.DropIndex(
                name: "IX_FindingNotes_FindingId_Ordinal",
                table: "FindingNotes");

            migrationBuilder.DropColumn(
                name: "State",
                table: "Flags");

            migrationBuilder.DropColumn(
                name: "AcceptedRevisionJson",
                table: "FlagDecisions");

            migrationBuilder.DropColumn(
                name: "OperationKey",
                table: "FlagDecisions");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "FlagDecisions");

            migrationBuilder.DropColumn(
                name: "SourceFlagId",
                table: "Findings");

            migrationBuilder.DropColumn(
                name: "ContentJson",
                table: "ContentRevisions");

            migrationBuilder.DropColumn(
                name: "ReferenceJson",
                table: "ContentRevisions");

            migrationBuilder.AlterColumn<string>(
                name: "DecidedBy",
                table: "FlagDecisions",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "TEXT");

            migrationBuilder.AddColumn<byte[]>(
                name: "EvidencePayloadJson",
                table: "ContentRevisions",
                type: "BLOB",
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddPrimaryKey(
                name: "PK_FindingNotes",
                table: "FindingNotes",
                columns: new[] { "FindingId", "Ordinal" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions",
                sql: "DecidedBy IS NULL OR length(trim(DecidedBy)) > 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_Outcome",
                table: "FlagDecisions",
                sql: "(Outcome = 'Accepted' AND FindingId IS NOT NULL AND FindingInitialRevisionId IS NOT NULL)\r\nOR (Outcome = 'Dismissed' AND FindingId IS NULL AND FindingInitialRevisionId IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_FindingNotes_FindingId_NoteId",
                table: "FindingNotes",
                columns: new[] { "FindingId", "NoteId" },
                unique: true);
        }
    }
}
