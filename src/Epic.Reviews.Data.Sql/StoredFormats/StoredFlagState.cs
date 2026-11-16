using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews.Data.Sql.StoredFormats;

/// <summary>
/// Converts between the state of a Flag and the text its row stores.
/// </summary>
/// <remarks>
/// The stored names are frozen here. Renaming a member of <see cref="FlagState"/> changes neither what is
/// stored nor how retained rows are read. Changing a stored name needs a migration of the retained rows.
/// </remarks>
internal static class StoredFlagState
{
    /// <summary>
    /// The stored name of a Flag that awaits its verdict.
    /// </summary>
    internal const string Raised = "Raised";

    /// <summary>
    /// The stored name of a Flag whose verdict established a Finding.
    /// </summary>
    internal const string Accepted = "Accepted";

    /// <summary>
    /// The stored name of a Flag whose verdict established none.
    /// </summary>
    internal const string Dismissed = "Dismissed";

    /// <summary>
    /// Writes a Flag state as its stored name.
    /// </summary>
    /// <param name="state">The state of the aggregate.</param>
    /// <returns>The stored name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The state has no stored name.</exception>
    internal static string Write(FlagState state) => state switch
    {
        FlagState.Raised => Raised,
        FlagState.Accepted => Accepted,
        FlagState.Dismissed => Dismissed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "The Flag state has no stored name.")
    };

    /// <summary>
    /// Reads the Flag state of a stored row.
    /// </summary>
    /// <param name="stored">The stored name.</param>
    /// <returns>The state of the aggregate.</returns>
    /// <exception cref="InvalidDataException">The stored name is not one of the frozen names.</exception>
    internal static FlagState Read(string stored) => stored switch
    {
        Raised => FlagState.Raised,
        Accepted => FlagState.Accepted,
        Dismissed => FlagState.Dismissed,
        _ => throw new InvalidDataException("Stored Flag state is invalid.")
    };
}
