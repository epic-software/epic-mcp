using Microsoft.EntityFrameworkCore;

namespace Epic.Labs.Findings.Persistence;

/// <summary>Formats the database-assigned number for user-facing references.</summary>
internal sealed record FindingDisplayNumber(string FindingId, long Number)
{
    /// <summary>Provides a composable join for Finding projections.</summary>
    internal static IQueryable<FindingDisplayNumber> Query(FindingsDbContext db) =>
        db.Database.SqlQueryRaw<FindingDisplayNumber>(
            "SELECT finding_id AS FindingId, number AS Number FROM finding_display_numbers");

    /// <summary>Keeps the prefix and padding consistent across callers.</summary>
    internal static string Format(long number) => FormattableString.Invariant($"FND-{number:D4}");
}
