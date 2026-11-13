namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives SQLite the same culture-independent Unicode search semantics as the application.
/// </summary>
internal static class ReviewTextSearch
{
    /// <summary>
    /// Preserves accents and treats search metacharacters as literal text.
    /// </summary>
    public static bool Contains(string value, string term) =>
        value.Contains(term, StringComparison.OrdinalIgnoreCase);
}
