using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between the status of an attempt to open an issue and the text its row and its receipt store.
/// </summary>
/// <remarks>
/// The stored names are frozen here. Renaming a member of <see cref="FindingIssueStatus"/> changes neither
/// what is stored nor how retained rows are read. Changing a stored name needs a migration of the retained rows.
/// </remarks>
internal static class StoredIssueStatus
{
    /// <summary>
    /// The stored name of an attempt whose outcome cannot be proved.
    /// </summary>
    internal const string Uncertain = "Uncertain";

    /// <summary>
    /// The stored name of an attempt the provider refused.
    /// </summary>
    internal const string Rejected = "Rejected";

    /// <summary>
    /// The stored name of an issue the provider acknowledged.
    /// </summary>
    internal const string Opened = "Opened";

    /// <summary>
    /// Writes an issue status as its stored name.
    /// </summary>
    /// <param name="status">The status of the attempt.</param>
    /// <returns>The stored name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The status has no stored name.</exception>
    internal static string Write(FindingIssueStatus status) => status switch
    {
        FindingIssueStatus.Uncertain => Uncertain,
        FindingIssueStatus.Rejected => Rejected,
        FindingIssueStatus.Opened => Opened,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "The issue status has no stored name.")
    };

    /// <summary>
    /// Reads the issue status of a stored row or receipt.
    /// </summary>
    /// <param name="stored">The stored name.</param>
    /// <returns>The status of the attempt.</returns>
    /// <exception cref="InvalidDataException">The stored name is not one of the frozen names.</exception>
    internal static FindingIssueStatus Read(string stored) => stored switch
    {
        Uncertain => FindingIssueStatus.Uncertain,
        Rejected => FindingIssueStatus.Rejected,
        Opened => FindingIssueStatus.Opened,
        _ => throw new InvalidDataException("Stored issue status is invalid.")
    };
}
