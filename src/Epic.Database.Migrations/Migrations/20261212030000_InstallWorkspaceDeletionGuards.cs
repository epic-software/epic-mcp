using Epic.Database.Maintenance;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Migrations.Migrations;

/// <summary>
/// Installs the scoped write guards after SQLite has finished rebuilding their tables.
/// </summary>
[DbContext(typeof(EpicDbContext))]
[Migration("20261212030000_InstallWorkspaceDeletionGuards")]
public sealed class InstallWorkspaceDeletionGuards : Migration
{
    /// <summary>
    /// Identifies the guards installed inside the workspace deletion rebuild transaction.
    /// </summary>
    internal const string Id = "20261212030000_InstallWorkspaceDeletionGuards";

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        WorkspaceDeletionSchema.InstallRevisionGuards(migrationBuilder);
        GuardDossierSource(migrationBuilder, "INSERT");
        GuardDossierSource(migrationBuilder, "UPDATE");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("Restore the database backup that matches the earlier Epic package.");

    private static void GuardDossierSource(MigrationBuilder migrationBuilder, string verb) => migrationBuilder.Sql($"""
        CREATE TRIGGER "GuardIndexDossierSourceScope_{verb}" BEFORE {verb} ON IndexDossierSources
        WHEN NOT EXISTS (
            SELECT 1 FROM IndexDossierRevisions r JOIN IndexDossiers d ON d.DossierId = r.DossierId
            WHERE r.RevisionId = NEW.RevisionId AND r.WorkspaceId = NEW.WorkspaceId AND d.IndexKey = NEW.IndexKey
        )
        BEGIN
            SELECT RAISE(ABORT, 'The document and dossier must belong to the same index.');
        END;
        """);
}
