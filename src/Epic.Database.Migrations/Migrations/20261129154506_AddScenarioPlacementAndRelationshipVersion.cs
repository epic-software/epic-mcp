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
    /// <summary>
    /// Copies the placement that earlier builds kept inside the narrative document to the placement columns.
    /// </summary>
    /// <remarks>
    /// Unnamed sections sort after named sections. Named sections and positions retain their prior defaults. Of
    /// several overviews in one group only the first by scenario ID stays an overview, because the
    /// application has always refused a second one and the unique index now does. A narrative that is not
    /// JSON is left alone: it keeps no placement and fails on read, as it did before.
    /// </remarks>
    internal const string MovePlacementToColumns = """
        UPDATE "DesignerScenarios" SET
            "Section" = COALESCE(json_extract("Narrative", '$.Placement.Section'), ''),
            "SectionGroup" = NULLIF(json_extract("Narrative", '$.Placement.Group'), ''),
            "SectionOrder" = CASE
                WHEN COALESCE(json_extract("Narrative", '$.Placement.Section'), '') = '' THEN 2147483647
                ELSE MAX(COALESCE(json_extract("Narrative", '$.Placement.SectionOrder'), 0), 0)
            END,
            "Position" = MAX(COALESCE(json_extract("Narrative", '$.Placement.Position'), 0), 0),
            "IsGroupOverview" = COALESCE(json_extract("Narrative", '$.Placement.IsGroupOverview'), 0) <> 0
                AND NULLIF(json_extract("Narrative", '$.Placement.Group'), '') IS NOT NULL
                AND NOT EXISTS (
                    SELECT 1 FROM "DesignerScenarios" AS "kept"
                    WHERE "kept"."WorkspaceId" = "DesignerScenarios"."WorkspaceId" AND "kept"."DomainId" = "DesignerScenarios"."DomainId"
                        AND "kept"."Id" < "DesignerScenarios"."Id" AND json_valid("kept"."Narrative")
                        AND COALESCE(json_extract("kept"."Narrative", '$.Placement.IsGroupOverview'), 0) <> 0
                        AND COALESCE(json_extract("kept"."Narrative", '$.Placement.Section'), '')
                            = COALESCE(json_extract("DesignerScenarios"."Narrative", '$.Placement.Section'), '')
                        AND json_extract("kept"."Narrative", '$.Placement.Group') = json_extract("DesignerScenarios"."Narrative", '$.Placement.Group'))
        WHERE json_valid("Narrative") AND json_type("Narrative", '$.Placement') = 'object';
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
        migrationBuilder.Sql("""
            ALTER TABLE "DesignerScenarios" ADD COLUMN "SectionOrder" INTEGER
                CONSTRAINT "CK_DesignerScenarios_Placement" CHECK (
                    (Section IS NULL AND SectionGroup IS NULL AND SectionOrder IS NULL AND Position IS NULL AND IsGroupOverview = 0)
                    OR (Section IS NOT NULL AND SectionOrder IS NOT NULL AND SectionOrder >= 0 AND Position IS NOT NULL AND Position >= 0));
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
