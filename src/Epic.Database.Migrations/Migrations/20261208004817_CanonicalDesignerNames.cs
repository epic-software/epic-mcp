using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261208004817_CanonicalDesignerNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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
            nullable: true,
            computedColumnSql: "epic_name_key(\"Name\")",
            stored: false);

        migrationBuilder.AddColumn<string>(
            name: "NameKey",
            table: "DesignerConcepts",
            type: "TEXT",
            nullable: true,
            computedColumnSql: "epic_name_key(\"Name\")",
            stored: false);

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
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_DesignerFields_DomainId_ConceptId_NameKey",
            table: "DesignerFields");

        migrationBuilder.DropIndex(
            name: "IX_DesignerConcepts_DomainId_NameKey",
            table: "DesignerConcepts");

        migrationBuilder.DropColumn(
            name: "NameKey",
            table: "DesignerFields");

        migrationBuilder.DropColumn(
            name: "NameKey",
            table: "DesignerConcepts");

        migrationBuilder.CreateIndex(
            name: "IX_DesignerFields_DomainId_ConceptId_Name",
            table: "DesignerFields",
            columns: new[] { "DomainId", "ConceptId", "Name" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DesignerConcepts_DomainId_Name",
            table: "DesignerConcepts",
            columns: new[] { "DomainId", "Name" },
            unique: true);
    }
}
