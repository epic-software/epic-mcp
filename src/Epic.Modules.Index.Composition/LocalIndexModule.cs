using Epic.Infra.Hosted.Addressing;
using Epic.Infra.Sqlite;

namespace Epic.Modules.Index.Composition;

/// <summary>
/// Composes the Index module of an installation on a PC: its indexes in the SQLite database, and those of a host next
/// to them when the installation is connected to one.
/// </summary>
public static class LocalIndexModule
{
    /// <summary>
    /// A path of the Index API on a host, where the sign-in for connected mode starts.
    /// </summary>
    public const string HostSignInPath = HostIndexes.SignInPath;

    /// <summary>
    /// Creates the module on the local database it is given, for the mode that the settings name.
    /// </summary>
    /// <param name="databasePath">
    /// The absolute path of the local database. The program resolves it once at start: the module reads nothing from
    /// the process and has no default.
    /// </param>
    /// <param name="hosted">
    /// The validated settings of a host: the module then offers the indexes on that host next to the indexes in the
    /// local database. <see langword="null"/> for standalone mode, where the local database is the only storage.
    /// </param>
    /// <returns>The module, which opens the database when it is initialized.</returns>
    /// <exception cref="ArgumentException">The database path is null, blank or not absolute.</exception>
    public static IndexModule Create(string databasePath, HostSettings? hosted = null) =>
        new(new SqliteIndexStorage(EpicDatabase.RequirePath(databasePath)), hosted is null ? null : new HostIndexes(hosted));
}
