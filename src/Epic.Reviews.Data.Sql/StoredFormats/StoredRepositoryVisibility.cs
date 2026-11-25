using Epic.Reviews.Contracts.Issues;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between the visibility an author confirmed and the text an issue receipt stores.
/// </summary>
/// <remarks>
/// The stored names are frozen here. Renaming a member of <see cref="RepositoryVisibility"/> changes neither
/// what is stored nor how retained receipts are read.
/// </remarks>
internal static class StoredRepositoryVisibility
{
    private const string Private = "Private";
    private const string Internal = "Internal";
    private const string Public = "Public";

    /// <summary>
    /// Writes a visibility as its stored name.
    /// </summary>
    /// <param name="visibility">The confirmed visibility.</param>
    /// <returns>The stored name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The visibility has no stored name.</exception>
    internal static string Write(RepositoryVisibility visibility) => visibility switch
    {
        RepositoryVisibility.Private => Private,
        RepositoryVisibility.Internal => Internal,
        RepositoryVisibility.Public => Public,
        _ => throw new ArgumentOutOfRangeException(nameof(visibility), visibility, "The visibility has no stored name.")
    };

    /// <summary>
    /// Reads the visibility of a stored receipt.
    /// </summary>
    /// <param name="stored">The stored name.</param>
    /// <returns>The confirmed visibility.</returns>
    /// <exception cref="InvalidDataException">The stored name is not one of the frozen names.</exception>
    internal static RepositoryVisibility Read(string stored) => stored switch
    {
        Private => RepositoryVisibility.Private,
        Internal => RepositoryVisibility.Internal,
        Public => RepositoryVisibility.Public,
        _ => throw new InvalidDataException("Stored repository visibility is invalid.")
    };
}
