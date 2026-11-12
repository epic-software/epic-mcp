using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLegacyReviewMetadata : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Repositories_OrganizationId_LegacyKey",
                table: "Repositories");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_LiveEvidence",
                table: "FlagDecisions");

            migrationBuilder.DropColumn(
                name: "LegacyKey",
                table: "Repositories");

            migrationBuilder.DropColumn(
                name: "ImportedUpdatedOffsetMinutes",
                table: "Flags");

            migrationBuilder.DropColumn(
                name: "ImportedUpdatedUtcTicks",
                table: "Flags");

            migrationBuilder.DropColumn(
                name: "LegacyEnvelope",
                table: "Flags");

            migrationBuilder.DropColumn(
                name: "IsLegacy",
                table: "FlagDecisions");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions",
                sql: "DecidedBy IS NULL OR length(trim(DecidedBy)) > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_FlagDecisions_Actor",
                table: "FlagDecisions");

            migrationBuilder.AddColumn<string>(
                name: "LegacyKey",
                table: "Repositories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<short>(
                name: "ImportedUpdatedOffsetMinutes",
                table: "Flags",
                type: "INTEGER",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddColumn<long>(
                name: "ImportedUpdatedUtcTicks",
                table: "Flags",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "LegacyEnvelope",
                table: "Flags",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsLegacy",
                table: "FlagDecisions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Repositories_OrganizationId_LegacyKey",
                table: "Repositories",
                columns: new[] { "OrganizationId", "LegacyKey" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_FlagDecisions_LiveEvidence",
                table: "FlagDecisions",
                sql: "IsLegacy = 1 OR (IsLegacy = 0 AND DecidedBy IS NOT NULL AND length(trim(DecidedBy)) > 0\r\n    AND (Outcome = 'Dismissed' OR ReviewedRevisionId = FindingInitialRevisionId))");
        }
    }
}
