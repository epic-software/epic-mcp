using Epic.Infra.Sqlite;
using Epic.Reviews;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Creates independent review units of work for the selected database.
/// </summary>
internal static class ReviewsDbContextFactory
{
    /// <summary>
    /// Prevents one operation tracking state from leaking into another.
    /// </summary>
    internal static ReviewsDbContext Create(string path, SqliteOpenMode mode = SqliteOpenMode.ReadWrite) => ReviewsDbContext.Create(path, mode);
}
