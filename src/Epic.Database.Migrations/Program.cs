using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

// The app host resolves the same shared frameworks as Epic before entering this read-only check.
if (args is ["--check-runtime"])
{
    return 0;
}

try
{
    if (args is ["prepare", string database])
    {
        string path = EpicDatabase.ResolvePath(database);
        await EpicDatabaseMigrator.ApplyAsync(path);
        Console.WriteLine($"Prepared database {path}");
        return 0;
    }

    if (args is ["copy", string source, string destination])
    {
        string sourcePath = EpicDatabase.ResolvePath(source);
        string destinationPath = EpicDatabase.ResolvePath(destination);
        if (!File.Exists(sourcePath) || File.Exists(destinationPath))
        {
            throw new ArgumentException("Copy needs an existing source and a new destination.");
        }

        string directory = Path.GetDirectoryName(destinationPath)!;
        string temporaryPath = Path.Combine(directory, $".epic-backup-{Guid.NewGuid():N}.db");
        // The copy holds the same pull request text as the source, so it starts private as well.
        EpicDatabase.CreatePrivateFile(temporaryPath);
        var backupConnection = new SqliteConnectionStringBuilder(EpicDatabase.ConnectionString(temporaryPath)) { Pooling = false };
        try
        {
            using (var reader = new SqliteConnection(EpicDatabase.ConnectionString(sourcePath, SqliteOpenMode.ReadWrite)))
            using (var writer = new SqliteConnection(backupConnection.ConnectionString))
            {
                reader.Open();
                writer.Open();
                reader.BackupDatabase(writer);
            }

            SnapshotPublication.Publish(temporaryPath, destinationPath);
        }
        catch (IOException error) when (File.Exists(destinationPath))
        {
            throw new ArgumentException("Copy needs an existing source and a new destination.", error);
        }
        finally
        {
            SnapshotPublication.CleanUp(temporaryPath, Console.Error);
        }

        Console.WriteLine($"Copied database to {destinationPath}");
        return 0;
    }

    Console.Error.WriteLine("Usage: Epic.Database.Migrations prepare <absolute-database-path> | copy <absolute-source> <absolute-destination>");
    return 2;
}
catch (SqliteSchemaException)
{
    Console.Error.WriteLine("Unsupported Epic database schema. Use the matching Epic release; older releases cannot downgrade this database.");
    return 1;
}
catch (Exception error)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}
finally
{
    // The connections are pooled. The installers move the database files right after a command returns, so
    // the files are released here and not left to process exit. A writable last connection lets SQLite
    // checkpoint and remove its own WAL sidecars.
    EpicDatabase.ReleasePooledConnections();
}
