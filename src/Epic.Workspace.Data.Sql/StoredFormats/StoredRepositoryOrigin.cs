using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Freezes the origin names stored in SQLite independently of the domain enum.
/// </summary>
internal sealed class StoredRepositoryOrigin() : ValueConverter<RepositoryOrigin, string>(value => Write(value), stored => Read(stored))
{
    private const string UnknownName = "Unknown";
    private const string LocalName = "Local";
    private const string GitHubName = "GitHub";
    private const string AzureDevOpsName = "AzureDevOps";

    /// <summary>
    /// Limits retained values to the names that can be decoded.
    /// </summary>
    internal const string Constraint = $"Origin IN ('{UnknownName}', '{LocalName}', '{GitHubName}', '{AzureDevOpsName}')";

    /// <summary>
    /// Writes the frozen name of an admitted value.
    /// </summary>
    internal static string Write(RepositoryOrigin value) => value switch
    {
        RepositoryOrigin.Unknown => UnknownName,
        RepositoryOrigin.Local => LocalName,
        RepositoryOrigin.GitHub => GitHubName,
        RepositoryOrigin.AzureDevOps => AzureDevOpsName,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The origin has no stored name.")
    };

    /// <summary>
    /// Reads an exact stored name, with unknown names treated as damaged data.
    /// </summary>
    internal static RepositoryOrigin Read(string stored) => stored switch
    {
        UnknownName => RepositoryOrigin.Unknown,
        LocalName => RepositoryOrigin.Local,
        GitHubName => RepositoryOrigin.GitHub,
        AzureDevOpsName => RepositoryOrigin.AzureDevOps,
        _ => throw new InvalidDataException("A SQLite row has an invalid origin.")
    };
}
