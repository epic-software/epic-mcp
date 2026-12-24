using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261224144814_KeepRecordedEvidence : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DisplayKey",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Organization",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Provider",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RecordedAtUtc",
            table: "DesignerWorkItemReferences",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ServiceUrl",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Url",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RecordedAtUtc",
            table: "DesignerGitRepositorySources",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ServiceUrl",
            table: "DesignerGitRepositorySources",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AlterColumn<string>(
            name: "Excerpt",
            table: "DesignerCodeLocations",
            type: "TEXT",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "TEXT");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DisplayKey",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "Organization",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "Provider",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "RecordedAtUtc",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "ServiceUrl",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "Url",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "RecordedAtUtc",
            table: "DesignerGitRepositorySources");

        migrationBuilder.DropColumn(
            name: "ServiceUrl",
            table: "DesignerGitRepositorySources");

        migrationBuilder.AlterColumn<string>(
            name: "Excerpt",
            table: "DesignerCodeLocations",
            type: "TEXT",
            nullable: false,
            defaultValue: "",
            oldClrType: typeof(string),
            oldType: "TEXT",
            oldNullable: true);
    }
}
