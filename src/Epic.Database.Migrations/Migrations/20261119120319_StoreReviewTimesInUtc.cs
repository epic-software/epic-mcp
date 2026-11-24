using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Epic.Database.Migrations.Migrations;

/// <inheritdoc />
public partial class _20261119120319_StoreReviewTimesInUtc : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Prepare this Reviews database upgrade using epic database prepare.");

    internal const string Id = "20261119120319_StoreReviewTimesInUtc";

    internal static void BuildAtomicUpgrade(MigrationBuilder migrationBuilder)
    {
        // SQLite's column rebuild copies values verbatim. Convert the legacy offset text before that copy.
        foreach ((string table, string column) in TextTimestamps())
        {
            migrationBuilder.Sql($"""
                UPDATE "{table}" SET "{column}" =
                    (unixepoch(substr("{column}", 1, 19) || substr("{column}", -6)) + 62135596800) * 10000000
                    + CASE WHEN substr("{column}", 20, 1) = '.'
                        THEN CAST(substr(substr("{column}", 21, length("{column}") - 26) || '0000000', 1, 7) AS INTEGER)
                        ELSE 0 END
                WHERE "{column}" IS NOT NULL;
                """);
        }

        migrationBuilder.DropCheckConstraint(
            name: "CK_Flags_RaisedOffset",
            table: "Flags");

        migrationBuilder.DropCheckConstraint(
            name: "CK_FlagDecisions_Offset",
            table: "FlagDecisions");

        migrationBuilder.DropIndex(
            name: "IX_Findings_CreatedUtcTicks_FindingId",
            table: "Findings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Findings_Chronology",
            table: "Findings");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Findings_Offsets",
            table: "Findings");

        migrationBuilder.DropColumn(
            name: "RaisedOffsetMinutes",
            table: "Flags");

        migrationBuilder.DropColumn(
            name: "DecidedOffsetMinutes",
            table: "FlagDecisions");

        migrationBuilder.DropColumn(
            name: "CreatedOffsetMinutes",
            table: "Findings");

        migrationBuilder.DropColumn(
            name: "UpdatedOffsetMinutes",
            table: "Findings");

        migrationBuilder.DropColumn(
            name: "CommittedOffsetMinutes",
            table: "FindingRegistrationReceipts");

        migrationBuilder.RenameColumn(
            name: "RaisedUtcTicks",
            table: "Flags",
            newName: "RaisedUtc");

        migrationBuilder.RenameIndex(
            name: "IX_Flags_RaisedUtcTicks_FlagId",
            table: "Flags",
            newName: "IX_Flags_RaisedUtc_FlagId");

        migrationBuilder.RenameColumn(
            name: "DecidedUtcTicks",
            table: "FlagDecisions",
            newName: "DecidedUtc");

        migrationBuilder.RenameColumn(
            name: "UpdatedUtcTicks",
            table: "Findings",
            newName: "UpdatedUtc");

        migrationBuilder.RenameColumn(
            name: "CreatedUtcTicks",
            table: "Findings",
            newName: "CreatedUtc");

        migrationBuilder.RenameIndex(
            name: "IX_Findings_UpdatedUtcTicks_FindingId",
            table: "Findings",
            newName: "IX_Findings_UpdatedUtc_FindingId");

        migrationBuilder.RenameColumn(
            name: "CommittedUtcTicks",
            table: "FindingRegistrationReceipts",
            newName: "CommittedUtc");

        migrationBuilder.AlterColumn<long>(
            name: "ObservedAtUtc",
            table: "PullRequests",
            type: "INTEGER",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<long>(
            name: "CreatedAtUtc",
            table: "PullRequests",
            type: "INTEGER",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.AlterColumn<long>(
            name: "ClosedAtUtc",
            table: "PullRequests",
            type: "INTEGER",
            nullable: true,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT",
            oldNullable: true);

        migrationBuilder.AlterColumn<long>(
            name: "UpdatedAt",
            table: "FindingNotes",
            type: "INTEGER",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT");

        migrationBuilder.AlterColumn<long>(
            name: "CreatedAt",
            table: "FindingNotes",
            type: "INTEGER",
            nullable: false,
            oldClrType: typeof(DateTimeOffset),
            oldType: "TEXT");

        migrationBuilder.CreateIndex(
            name: "IX_Findings_CreatedUtc_FindingId",
            table: "Findings",
            columns: new[] { "CreatedUtc", "FindingId" },
            descending: new[] { true, false });

        migrationBuilder.AddCheckConstraint(
            name: "CK_Findings_Chronology",
            table: "Findings",
            sql: "UpdatedUtc >= CreatedUtc");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The Reviews UTC migration cannot be downgraded. Restore a matching database backup.");

    private static (string Table, string Column)[] TextTimestamps() =>
        [("PullRequests", "CreatedAtUtc"), ("PullRequests", "ClosedAtUtc"), ("PullRequests", "ObservedAtUtc"),
         ("FindingNotes", "CreatedAt"), ("FindingNotes", "UpdatedAt")];
}
