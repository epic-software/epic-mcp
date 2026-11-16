using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between the status of a comment publication and the text its row and its receipt store.
/// </summary>
/// <remarks>
/// The stored names are frozen here. Renaming a member of <see cref="FindingCommentStatus"/> changes neither
/// what is stored nor how retained rows are read. Changing a stored name needs a migration of the retained rows.
/// </remarks>
internal static class StoredCommentStatus
{
    /// <summary>
    /// The stored name of a publication whose outcome cannot be proved.
    /// </summary>
    internal const string Uncertain = "Uncertain";

    /// <summary>
    /// The stored name of a publication the provider refused.
    /// </summary>
    internal const string Rejected = "Rejected";

    /// <summary>
    /// The stored name of a publication the provider acknowledged.
    /// </summary>
    internal const string Posted = "Posted";

    /// <summary>
    /// Writes a publication status as its stored name.
    /// </summary>
    /// <param name="status">The status of the publication.</param>
    /// <returns>The stored name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The status has no stored name.</exception>
    internal static string Write(FindingCommentStatus status) => status switch
    {
        FindingCommentStatus.Uncertain => Uncertain,
        FindingCommentStatus.Rejected => Rejected,
        FindingCommentStatus.Posted => Posted,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "The comment status has no stored name.")
    };

    /// <summary>
    /// Reads the publication status of a stored row or receipt.
    /// </summary>
    /// <param name="stored">The stored name.</param>
    /// <returns>The status of the publication.</returns>
    /// <exception cref="InvalidDataException">The stored name is not one of the frozen names.</exception>
    internal static FindingCommentStatus Read(string stored) => stored switch
    {
        Uncertain => FindingCommentStatus.Uncertain,
        Rejected => FindingCommentStatus.Rejected,
        Posted => FindingCommentStatus.Posted,
        _ => throw new InvalidDataException("Stored comment status is invalid.")
    };
}
