using Epic.Workspace.Domain;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Epic.Workspace.Data.Sql.StoredFormats;

/// <summary>
/// Freezes the provider names stored in SQLite independently of the domain enum.
/// </summary>
internal sealed class StoredRemoteProvider() : ValueConverter<RemoteProvider, string>(value => Write(value), stored => Read(stored))
{
    private const string GitHubName = "GitHub";
    private const string AzureDevOpsName = "AzureDevOps";

    /// <summary>
    /// Limits retained values to the names that can be decoded.
    /// </summary>
    internal const string Constraint = $"Provider IN ('{GitHubName}', '{AzureDevOpsName}')";

    /// <summary>
    /// Writes the frozen name of an admitted value.
    /// </summary>
    internal static string Write(RemoteProvider value) => value switch
    {
        RemoteProvider.GitHub => GitHubName,
        RemoteProvider.AzureDevOps => AzureDevOpsName,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "The provider has no stored name.")
    };

    /// <summary>
    /// Reads an exact stored name, with unknown names treated as damaged data.
    /// </summary>
    internal static RemoteProvider Read(string stored) => stored switch
    {
        GitHubName => RemoteProvider.GitHub,
        AzureDevOpsName => RemoteProvider.AzureDevOps,
        _ => throw new InvalidDataException("A SQLite row has an invalid provider.")
    };
}
