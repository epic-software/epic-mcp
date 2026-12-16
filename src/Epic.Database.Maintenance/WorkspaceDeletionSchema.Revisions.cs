using Microsoft.EntityFrameworkCore.Migrations;

namespace Epic.Database.Maintenance;

public static partial class WorkspaceDeletionSchema
{
    /// <summary>
    /// Adds the fixed revision and write guards after SQLite has rebuilt the catalog tables.
    /// </summary>
    public static void InstallRevisionGuards(MigrationBuilder migrationBuilder)
    {
        foreach (OwnedTable table in Tables)
        {
            InstallTriggers(migrationBuilder, table, "INSERT", table.Owner("NEW"));
            InstallTriggers(migrationBuilder, table, "UPDATE", $"{table.Owner("OLD")}, {table.Owner("NEW")}");
            InstallTriggers(migrationBuilder, table, "DELETE", table.Owner("OLD"));
        }
    }

    private static void InstallTriggers(MigrationBuilder migrationBuilder, OwnedTable table, string verb, string owners)
    {
        migrationBuilder.Sql($"""
            CREATE TRIGGER "GuardWorkspaceDeletion_{table.Name}_{verb}" BEFORE {verb} ON "{table.Name}"
            WHEN EXISTS (
                SELECT 1 FROM WorkspaceDeletionOperations
                WHERE Phase IN (0, 1) AND WorkspaceId IN ({owners})
            )
            BEGIN
                SELECT RAISE(ABORT, '{GuardMessage}');
            END;
            """);

        if (table.Name != "Workspaces")
        {
            migrationBuilder.Sql($"""
                CREATE TRIGGER "ReviseWorkspaceDeletion_{table.Name}_{verb}" AFTER {verb} ON "{table.Name}"
                BEGIN
                    UPDATE Workspaces SET DeletionRevision = DeletionRevision + 1
                    WHERE WorkspaceId IN ({owners}) AND NOT EXISTS (
                        SELECT 1 FROM WorkspaceDeletionOperations o
                        WHERE o.WorkspaceId = Workspaces.WorkspaceId AND o.Phase = 2
                    );
                END;
                """);
        }
        else if (verb == "UPDATE")
        {
            migrationBuilder.Sql("""
                CREATE TRIGGER "ReviseWorkspaceDeletion_Workspaces_UPDATE" AFTER UPDATE ON Workspaces
                WHEN OLD.DeletionRevision = NEW.DeletionRevision
                BEGIN
                    UPDATE Workspaces SET DeletionRevision = DeletionRevision + 1 WHERE WorkspaceId = NEW.WorkspaceId;
                END;
                """);
        }
    }
}
