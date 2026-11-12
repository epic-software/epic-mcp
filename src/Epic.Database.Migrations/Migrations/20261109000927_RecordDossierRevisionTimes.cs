using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations
{
    /// <inheritdoc />
    public partial class RecordDossierRevisionTimes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CreatedAtUtc",
                table: "IndexDossierRevisions",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CreatedAtUtc",
                table: "IndexDossierRevisions");
        }
    }
}
