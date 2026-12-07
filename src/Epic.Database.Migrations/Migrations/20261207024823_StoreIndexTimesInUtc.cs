using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261207024823_StoreIndexTimesInUtc : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Prepare this Index database upgrade using epic database prepare.");

    /// <summary>
    /// Names this migration in the guarded production path.
    /// </summary>
    internal const string Id = "20261207024823_StoreIndexTimesInUtc";

    /// <summary>
    /// Rebuilds the revision tables after converting the timestamp text.
    /// </summary>
    internal static void BuildAtomicUpgrade(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<long>(
            name: "CreatedAtUtc",
            table: "IndexStatementRevisions",
            type: "INTEGER",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<long>(
            name: "CreatedAtUtc",
            table: "IndexRecordingRevisions",
            type: "INTEGER",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<long>(
            name: "CreatedAtUtc",
            table: "IndexDossierRevisions",
            type: "INTEGER",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT",
            oldNullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the database backup that matches the earlier Epic package.");
}
