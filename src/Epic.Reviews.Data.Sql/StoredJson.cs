namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Lets a query read one value inside a stored JSON document, without loading the document.
/// </summary>
internal static class StoredJson
{
    /// <summary>
    /// The name of the SQLite function that queries call for <see cref="Text"/>.
    /// </summary>
    internal const string FunctionName = "json_extract";

    /// <summary>
    /// Reads the text at a path of a stored JSON document. The database evaluates it as part of a query.
    /// </summary>
    /// <param name="json">The stored document column.</param>
    /// <param name="path">A constant SQLite JSON path, such as <c>$.Reporter.DisplayName</c>.</param>
    /// <returns>The value at the path, or null when the document has none.</returns>
    /// <exception cref="NotSupportedException">The method is called outside a query.</exception>
    public static string? Text(string json, string path) =>
        throw new NotSupportedException("StoredJson.Text is translated to SQL and cannot run in memory.");
}
