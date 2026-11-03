using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Epic.Labs.Findings.Persistence;

/// <summary>
/// Shares connection policy between runtime and EF tooling.
/// </summary>
internal static class FindingsDatabase
{
    internal static string ResolvePath(string? configured) => Path.GetFullPath(
        string.IsNullOrWhiteSpace(configured) ? Path.Combine("data", "findings.db") : configured,
        AppContext.BaseDirectory);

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
        .UseSqlite(FindingsDatabase.ConnectionString(FindingsDatabase.ResolvePath(
            Environment.GetEnvironmentVariable("MCP_FINDINGS_DATABASE")))).Options);
}
