using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261207230241_RecordScenarioCreations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DesignerScenarioCreations",
            columns: table => new
            {
                WorkspaceId = table.Column<string>(type: "TEXT", nullable: false),
                DomainId = table.Column<string>(type: "TEXT", nullable: false),
                IdempotencyKey = table.Column<string>(type: "TEXT", nullable: false),
                ScenarioId = table.Column<string>(type: "TEXT", nullable: false),
                Fingerprint = table.Column<string>(type: "TEXT", nullable: false),
                Receipt = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesignerScenarioCreations", x => new { x.WorkspaceId, x.DomainId, x.IdempotencyKey });
                table.ForeignKey(
                    name: "FK_DesignerScenarioCreations_DesignerScenarios_WorkspaceId_DomainId_ScenarioId",
                    columns: x => new { x.WorkspaceId, x.DomainId, x.ScenarioId },
                    principalTable: "DesignerScenarios",
                    principalColumns: new[] { "WorkspaceId", "DomainId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DesignerScenarioCreations_WorkspaceId_DomainId_ScenarioId",
            table: "DesignerScenarioCreations",
            columns: new[] { "WorkspaceId", "DomainId", "ScenarioId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DesignerScenarioCreations");
    }
}
