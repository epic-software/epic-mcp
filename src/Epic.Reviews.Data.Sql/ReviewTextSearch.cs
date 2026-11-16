namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Gives SQLite the same culture-independent Unicode search semantics as the application.
/// </summary>
internal static class ReviewTextSearch
{
    /// <summary>
    /// The name of the SQL function that queries call for <see cref="Contains"/>.
    /// </summary>
    internal const string FunctionName = "epic_contains";

    /// <summary>
    /// Tells whether a text contains a term, ignoring case and nothing else.
    /// </summary>
    /// <param name="value">The stored text.</param>
    /// <param name="term">The search term, taken literally.</param>
    /// <returns>True when the term occurs. Accents are significant and search metacharacters have no meaning.</returns>
    public static bool Contains(string value, string term) =>
        value.Contains(term, StringComparison.OrdinalIgnoreCase);
}
