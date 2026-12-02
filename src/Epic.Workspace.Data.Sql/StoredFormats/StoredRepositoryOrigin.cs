using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Converts the origin of a repository to the text its row stores.
/// </summary>
/// <remarks>
/// The stored names are frozen here, and the check constraint of the table lists the same four. Renaming a
/// member of <see cref="RepositoryOrigin"/> does not change what is stored. Changing a stored name needs a
/// migration of the retained rows and of the constraint. Nothing reads the origin back yet, so there is no
/// reader.
/// </remarks>
internal static class StoredRepositoryOrigin
{
    /// <summary>
    /// The stored name of a repository whose source could not be established.
    /// </summary>
    internal const string Unknown = "Unknown";

    /// <summary>
    /// The stored name of a repository that was registered from a local folder.
    /// </summary>
    internal const string Local = "Local";

    /// <summary>
    /// The stored name of a repository that originated on GitHub.
    /// </summary>
    internal const string GitHub = "GitHub";

    /// <summary>
    /// The stored name of a repository that originated on Azure DevOps.
    /// </summary>
    internal const string AzureDevOps = "AzureDevOps";

    /// <summary>
    /// Writes an origin as its stored name.
    /// </summary>
    /// <param name="origin">The origin of the repository.</param>
    /// <returns>The stored name.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The origin has no stored name.</exception>
    internal static string Write(RepositoryOrigin origin) => origin switch
    {
        RepositoryOrigin.Unknown => Unknown,
        RepositoryOrigin.Local => Local,
        RepositoryOrigin.GitHub => GitHub,
        RepositoryOrigin.AzureDevOps => AzureDevOps,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "The repository origin has no stored name.")
    };
}
