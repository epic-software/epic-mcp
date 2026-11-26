namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Reads a required navigation of a row that a query was expected to load.
/// </summary>
/// <remarks>
/// A required relationship always has its row, so an empty navigation means the query did not include it. That is
/// a programming error, not damaged data, and it is reported as one.
/// </remarks>
internal static class LoadedNavigation
{
    /// <summary>
    /// Returns the related row, or fails when the query did not load it.
    /// </summary>
    /// <typeparam name="T">The type of the related row.</typeparam>
    /// <param name="related">The navigation value.</param>
    /// <param name="navigation">The name of the navigation, for the failure message.</param>
    /// <returns>The related row.</returns>
    /// <exception cref="InvalidOperationException">The navigation was not loaded.</exception>
    internal static T Require<T>(T? related, string navigation)
        where T : class =>
        related ?? throw new InvalidOperationException($"The {navigation} of the row was not loaded.");
}
