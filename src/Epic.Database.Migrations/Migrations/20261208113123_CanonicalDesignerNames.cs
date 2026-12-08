using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <summary>
/// Stores the key under which a concept or field name is unique, so names that differ only by case are one
/// name for every letter and not for ASCII letters alone.
/// </summary>
/// <remarks>
/// The keys are ordinary text columns that the Designer adapter writes. SQLite folds ASCII letters only, so
/// the retained rows get their keys from a function that schema preparation registers on its own connection
/// for the duration of this migration. No table, index or trigger refers to that function afterwards.
/// </remarks>
public partial class _20261208113123_CanonicalDesignerNames : Migration
{
    /// <summary>
    /// Names this migration in the guarded production path.
    /// </summary>
    internal const string Id = "20261208113123_CanonicalDesignerNames";

    /// <summary>
    /// Names the function that writes the key of a retained name.
    /// </summary>
    internal const string NameKeyFunction = "epic_migration_designer_name_key";

    /// <summary>
    /// Names the function that stops the upgrade and reports two retained names with the same key.
    /// </summary>
    internal const string NameCollisionFunction = "epic_migration_designer_name_collision";

    /// <summary>
    /// Writes the key of every retained concept name.
    /// </summary>
    internal const string WriteConceptKeys = $"""
        UPDATE "DesignerConcepts" SET "NameKey" = {NameKeyFunction}("Name");
        """;

    /// <summary>
    /// Writes the key of every retained field name.
    /// </summary>
    internal const string WriteFieldKeys = $"""
        UPDATE "DesignerFields" SET "NameKey" = {NameKeyFunction}("Name");
        """;

    /// <summary>
    /// Reports the first domain that holds two concepts with the same key.
    /// </summary>
    /// <remarks>
    /// The earlier index compared names without regard to ASCII case only, so two names that differ in the
    /// case of another letter could be stored side by side. The unique index on the key would reject them
    /// without saying which names collide.
    /// </remarks>
    internal const string RejectConceptCollisions = $"""
        SELECT {NameCollisionFunction}('domain ' || "DomainId", min("Name"), max("Name"))
        FROM "DesignerConcepts"
        GROUP BY "DomainId", "NameKey"
        HAVING count(*) > 1
        ORDER BY "DomainId", "NameKey"
        LIMIT 1;
        """;

    /// <summary>
    /// Reports the first concept that holds two fields with the same key.
    /// </summary>
    internal const string RejectFieldCollisions = $"""
        SELECT {NameCollisionFunction}('concept ' || "ConceptId" || ' of domain ' || "DomainId", min("Name"), max("Name"))
        FROM "DesignerFields"
        GROUP BY "DomainId", "ConceptId", "NameKey"
        HAVING count(*) > 1
        ORDER BY "DomainId", "ConceptId", "NameKey"
        LIMIT 1;
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A name that the earlier ASCII comparison rejects has the same key, so the key indexes replace these.
        migrationBuilder.DropIndex(
            name: "IX_DesignerFields_DomainId_ConceptId_Name",
            table: "DesignerFields");

        migrationBuilder.DropIndex(
            name: "IX_DesignerConcepts_DomainId_Name",
            table: "DesignerConcepts");

        migrationBuilder.AddColumn<string>(
            name: "NameKey",
            table: "DesignerFields",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<string>(
            name: "NameKey",
            table: "DesignerConcepts",
            type: "TEXT",
            nullable: false,
            defaultValue: "");

        // The retained rows get their keys, and colliding names are reported, before the indexes are created.
        migrationBuilder.Sql(WriteConceptKeys);
        migrationBuilder.Sql(WriteFieldKeys);
        migrationBuilder.Sql(RejectConceptCollisions);
        migrationBuilder.Sql(RejectFieldCollisions);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerFields_DomainId_ConceptId_NameKey",
            table: "DesignerFields",
            columns: new[] { "DomainId", "ConceptId", "NameKey" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerConcepts_DomainId_NameKey",
            table: "DesignerConcepts",
            columns: new[] { "DomainId", "NameKey" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Designer name key migration cannot be downgraded. Restore a matching database backup.");
}
