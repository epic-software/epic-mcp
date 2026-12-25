using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261224161035_KeepWhoRecorded : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "RecordedBy",
            table: "DesignerWorkItemReferences",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RecordedBy",
            table: "DesignerGitRepositorySources",
            type: "TEXT",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RecordedBy",
            table: "DesignerWorkItemReferences");

        migrationBuilder.DropColumn(
            name: "RecordedBy",
            table: "DesignerGitRepositorySources");
    }
}
