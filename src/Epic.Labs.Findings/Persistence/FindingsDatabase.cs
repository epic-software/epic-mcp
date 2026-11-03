using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Gives the Epic host and maintenance tools a common SQLite location.
/// </summary>
public static class FindingsDatabase
{
    /// <summary>
    /// Resolves an explicit path or the user's shared Epic database.
    /// </summary>
    public static string ResolvePath(string? configured = null)
    {
        configured ??= Environment.GetEnvironmentVariable("EPIC_DATABASE");
        if (string.IsNullOrWhiteSpace(configured))
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Epic", "epic.db");

        if (!Path.IsPathFullyQualified(configured))
            throw new ArgumentException("Use an absolute Epic database path.", nameof(configured));

        return Path.GetFullPath(configured);
    }

    /// <summary>
    /// Enables foreign keys for every connection to the shared schema.
    /// </summary>
    internal static string ConnectionString(string path) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false,
        ForeignKeys = true,
        DefaultTimeout = 30
    }.ToString();
}

/// <summary>
/// Lets migration tooling build the model without starting the MCP host.
/// </summary>
internal sealed class FindingsDbContextFactory : IDesignTimeDbContextFactory<FindingsDbContext>
{
    /// <inheritdoc/>
    public FindingsDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<FindingsDbContext>()
        .UseSqlite(FindingsDatabase.ConnectionString(FindingsDatabase.ResolvePath())).Options);
}
