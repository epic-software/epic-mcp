using Epic.Infra.Sqlite;
using Epic.Mcp.Hosting;

namespace Epic.Mcp.Host;

/// <summary>
/// Reads, once at start, where the database of this installation is.
/// </summary>
internal static class LocalDatabase
{
    /// <summary>
    /// Reads the database path of the installation.
    /// </summary>
    /// <param name="readEnvironmentVariable">Reads a setting by name.</param>
    /// <returns>
    /// The full path that <see cref="EpicDatabase.PathVariable"/> names, or the user's default database when the
    /// variable is not set.
    /// </returns>
    /// <exception cref="ModuleException">
    /// MOD003 when the configured path is not absolute. Local Epic then does not start: resolving the path against
    /// the folder a client happened to start the process in would open a database the person did not name.
    /// </exception>
    internal static string ReadPath(Func<string, string?> readEnvironmentVariable)
    {
        try
        {
            return EpicDatabase.ResolvePath(readEnvironmentVariable(EpicDatabase.PathVariable));
        }
        catch (ArgumentException error)
        {
            throw new ModuleException("MOD003", $"{EpicDatabase.PathVariable} must be an absolute path.", error);
        }
    }
}
