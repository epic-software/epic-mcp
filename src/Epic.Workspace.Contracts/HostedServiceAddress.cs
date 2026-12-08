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
