using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Contracts;

/// <summary>
/// States which addresses Workspace accepts for a provider service and for a page within it.
/// </summary>
/// <remarks>
/// The application layer and the provider adapters ask this one type, so an address that one of them admits
/// is admitted by the other. The checks read only the address text and never contact the service.
/// </remarks>
public static class HostedServiceAddress
{
    /// <summary>
    /// Admits only absolute HTTPS addresses without credentials, queries or fragments.
    /// </summary>
    /// <param name="address">The address to judge, or null when there is none.</param>
    /// <returns>True when the address can name a provider service or a page of it.</returns>
    public static bool IsCleanHttps([NotNullWhen(true)] Uri? address) =>
        address is { IsAbsoluteUri: true, Scheme: "https", Host.Length: > 0, UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 };

    private const string GitHubHost = "github.com";
    private const string AzureDevOpsHost = "dev.azure.com";
    private const string AzureDevOpsLegacySuffix = ".visualstudio.com";

    /// <summary>
    /// Gives the one address of a provider service that Epic can read: GitHub at github.com, or an organization of
    /// Azure DevOps Services at dev.azure.com or at its older visualstudio.com address.
    /// </summary>
    /// <param name="provider">The name of the provider connection: GitHub or AzureDevOps.</param>
    /// <param name="address">The address to judge.</param>
    /// <returns>
    /// <c>https://github.com/</c> or <c>https://dev.azure.com/{organization}/</c>, with the organization in lower case,
    /// or <see langword="null"/> when the provider has no service at that address. A self-hosted service has none.
    /// </returns>
    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase",
        Justification = "The address is stored in lower case. Changing its case would orphan what was stored under it.")]
    public static Uri? Normalize(string? provider, Uri? address)
    {
        if (!IsCleanHttps(address) || !address.IsDefaultPort)
        {
            return null;
        }

        return provider switch
        {
            "GitHub" => address.Host == GitHubHost && address.AbsolutePath == "/" ? new Uri("https://" + GitHubHost + "/") : null,
            "AzureDevOps" => AzureDevOpsOrganization(address) is { Length: > 0 } name
                && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
                    ? new Uri("https://" + AzureDevOpsHost + "/" + name.ToLowerInvariant() + "/") : null,
            _ => null
        };
    }

    private static string? AzureDevOpsOrganization(Uri address)
    {
        if (address.Host.Equals(AzureDevOpsHost, StringComparison.OrdinalIgnoreCase))
        {
            return address.AbsolutePath.Trim('/');
        }

        return address.AbsolutePath == "/" && address.Host.EndsWith(AzureDevOpsLegacySuffix, StringComparison.OrdinalIgnoreCase)
            ? address.Host[..^AzureDevOpsLegacySuffix.Length] : null;
    }

    /// <summary>
    /// Requires a clean HTTPS candidate under the directory of a service endpoint, including its final path segment.
    /// </summary>
    /// <param name="endpoint">The service endpoint that scopes the candidate.</param>
    /// <param name="candidate">The address that must lie within the endpoint.</param>
    /// <returns>
    /// True when both addresses are clean HTTPS addresses and the candidate lies under the endpoint. An
    /// endpoint written without a trailing slash is read as a directory, so <c>https://host/org</c> contains
    /// <c>https://host/org/repo</c> and does not contain <c>https://host/organization</c>.
    /// </returns>
    public static bool Contains(Uri endpoint, Uri candidate)
    {
        if (!IsCleanHttps(endpoint) || !IsCleanHttps(candidate))
        {
            return false;
        }

        // Without the slash, IsBaseOf uses the parent of the endpoint's final segment.
        Uri directory = endpoint.AbsolutePath.EndsWith('/', StringComparison.Ordinal) ? endpoint : new Uri(endpoint.AbsoluteUri + "/");
        return directory.IsBaseOf(candidate);
    }
}
