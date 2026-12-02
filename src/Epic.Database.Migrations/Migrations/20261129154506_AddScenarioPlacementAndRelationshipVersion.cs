using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <summary>
/// Moves the placement of a scenario from its narrative document to columns, and gives a concept
/// relationship the version that guards its replacement and removal.
/// </summary>
public partial class _20261129154506_AddScenarioPlacementAndRelationshipVersion : Migration
{
    // Matches the Unicode whitespace trimmed by scenario authoring.
    private const string BlankCharacters = "char(9,10,11,12,13,32,133,160,5760,8192,8193,8194,8195,8196,8197,8198,8199,8200,8201,8202,8232,8233,8239,8287,12288)";

    /// <summary>
    /// Copies the placement that earlier builds kept inside the narrative document to the placement columns.
    /// </summary>
    /// <remarks>
    /// Unnamed sections sort after named sections. Named sections and positions retain their prior defaults.
    /// A valid overview names its section and group. Of several in the same group, only the first by ID stays an overview. A narrative that is not
    /// JSON is left alone: it keeps no placement and fails on read, as it did before.
    /// </remarks>
    internal const string MovePlacementToColumns = $$"""
        WITH placement AS (
            SELECT "WorkspaceId", "DomainId", "Id",
                   trim(COALESCE(json_extract("Narrative", '$.Placement.Section'), ''), {{BlankCharacters}}) AS Section,
                   NULLIF(trim(json_extract("Narrative", '$.Placement.Group'), {{BlankCharacters}}), '') AS SectionGroup,
                   MAX(COALESCE(json_extract("Narrative", '$.Placement.SectionOrder'), 0), 0) AS SectionOrder,
                   MAX(COALESCE(json_extract("Narrative", '$.Placement.Position'), 0), 0) AS Position,
                   COALESCE(json_extract("Narrative", '$.Placement.IsGroupOverview'), 0) = 1 AS WantsOverview
            FROM "DesignerScenarios"
            WHERE CASE WHEN json_valid("Narrative") THEN json_type("Narrative", '$.Placement') = 'object' ELSE 0 END
        )
        UPDATE "DesignerScenarios" AS scenario SET
            "Section" = own.Section,
            "SectionGroup" = CASE WHEN own.Section <> '' THEN own.SectionGroup END,
            "SectionOrder" = CASE WHEN own.Section = '' THEN 2147483647 ELSE own.SectionOrder END,
            "Position" = own.Position,
            "IsGroupOverview" = own.WantsOverview AND own.Section <> '' AND own.SectionGroup IS NOT NULL
                AND NOT EXISTS (
                    SELECT 1 FROM placement AS kept
                    WHERE kept.WorkspaceId = own.WorkspaceId AND kept.DomainId = own.DomainId AND kept.Id < own.Id
                        AND kept.WantsOverview AND kept.Section = own.Section AND kept.SectionGroup = own.SectionGroup)
        FROM placement AS own
        WHERE scenario.WorkspaceId = own.WorkspaceId AND scenario.DomainId = own.DomainId AND scenario.Id = own.Id;
        """;

    /// <summary>
    /// Removes the placement member from every narrative document, after its values were copied.
    /// </summary>
    internal const string RemovePlacementFromNarrative = """
        UPDATE "DesignerScenarios" SET "Narrative" = json_remove("Narrative", '$.Placement')
        WHERE json_valid("Narrative") AND json_type("Narrative", '$.Placement') IS NOT NULL;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "IsGroupOverview",
            table: "DesignerScenarios",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "Position",
            table: "DesignerScenarios",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Section",
            table: "DesignerScenarios",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SectionGroup",
            table: "DesignerScenarios",
            type: "TEXT",
            nullable: true);

        // Adding the check with the last placement column preserves the existing table and its data.
        migrationBuilder.Sql($$"""
            ALTER TABLE "DesignerScenarios" ADD COLUMN "SectionOrder" INTEGER
                CONSTRAINT "CK_DesignerScenarios_Placement" CHECK (
                    ((Section IS NULL AND SectionGroup IS NULL AND SectionOrder IS NULL AND Position IS NULL AND IsGroupOverview = 0)
                    OR (Section IS NOT NULL AND SectionOrder IS NOT NULL AND SectionOrder >= 0 AND Position IS NOT NULL AND Position >= 0))
                    AND IsGroupOverview IN (0, 1)
                    AND (IsGroupOverview = 0 OR (
                        Section IS NOT NULL AND trim(Section, {{BlankCharacters}}) <> ''
                        AND SectionGroup IS NOT NULL AND trim(SectionGroup, {{BlankCharacters}}) <> '')));
            """);

        migrationBuilder.AddColumn<long>(
            name: "Version",
            table: "DesignerConceptRelationships",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0L);

        // The retained rows get their placement before the catalogue indexes are created.
        migrationBuilder.Sql(MovePlacementToColumns);
        migrationBuilder.Sql(RemovePlacementFromNarrative);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerScenarios_WorkspaceId_DomainId_Section_Position",
            table: "DesignerScenarios",
            columns: new[] { "WorkspaceId", "DomainId", "Section", "Position" });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerScenarios_WorkspaceId_DomainId_Section_SectionGroup",
            table: "DesignerScenarios",
            columns: new[] { "WorkspaceId", "DomainId", "Section", "SectionGroup" },
            unique: true,
            filter: "\"IsGroupOverview\" = 1");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Designer placement migration cannot be downgraded. Restore a matching database backup.");
}
