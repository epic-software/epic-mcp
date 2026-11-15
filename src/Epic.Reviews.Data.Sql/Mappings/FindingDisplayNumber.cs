using Epic.Reviews;
using Epic.Reviews.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Formats the database-assigned number for user-facing references.
/// </summary>
internal sealed record FindingDisplayNumber(FindingId FindingId, long Number = 0)
{
    /// <summary>
    /// Provides a composable join for Finding projections.
    /// </summary>
    internal static IQueryable<FindingDisplayNumber> Query(ReviewsDbContext db) =>
        db.Set<FindingDisplayNumber>();

    /// <summary>
    /// Keeps the prefix and padding consistent across callers.
    /// </summary>
    internal static string Format(long number) => FormattableString.Invariant($"FND-{number:D4}");
}
