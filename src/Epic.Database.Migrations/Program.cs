using Epic.Database.Migrations;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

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

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        using (var reader = new SqliteConnection(EpicDatabase.ConnectionString(sourcePath, SqliteOpenMode.ReadWrite)))
        using (var writer = new SqliteConnection(EpicDatabase.ConnectionString(destinationPath)))
        {
            reader.Open();
            writer.Open();
            reader.BackupDatabase(writer);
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
