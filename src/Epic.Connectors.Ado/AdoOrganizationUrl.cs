using System.Diagnostics.CodeAnalysis;

namespace Epic.Connectors.Ado;

/// <summary>
/// Identifies an Azure DevOps Services organization that may receive the access token.
/// </summary>
/// <remarks>
/// An instance exists only after <see cref="TryCreate"/> accepted an address, so every place that holds one may
/// connect to it. This is the only place that knows which hosts belong to Azure DevOps Services. Instances are
/// immutable and safe to share between threads.
/// </remarks>
internal sealed record AdoOrganizationUrl
{
    internal const string CloudHost = "dev.azure.com";
    internal const string LegacyHostSuffix = ".visualstudio.com";

    private const string CloudAddress = "https://" + CloudHost + "/";

    private AdoOrganizationUrl(Uri value, string name)
    {
        Value = value;
        Key = CreateKey(name);
    }

    /// <summary>
    /// Gets the admitted address with a normalized organization path and its selected host alias.
    /// </summary>
    internal Uri Value { get; }

    /// <summary>
    /// Gets the one spelling of the organization that Reviews stores: <c>https://dev.azure.com/{name}</c> in
    /// lower case, for both host forms of the same organization.
    /// </summary>
    internal string Key { get; }

    /// <summary>
    /// Accepts only HTTPS addresses of one organization on an Azure DevOps Services host.
    /// </summary>
    /// <param name="candidate">The address to check. May be <see langword="null"/>.</param>
    /// <param name="organization">The organization, or <see langword="null"/> when the address is refused.</param>
    /// <returns>
    /// <see langword="true"/> for <c>https://dev.azure.com/{organization}</c> and
    /// <c>https://{organization}.visualstudio.com</c> on the default port, without user information, query or
    /// fragment; otherwise <see langword="false"/>.
    /// </returns>
    internal static bool TryCreate(Uri? candidate, [NotNullWhen(true)] out AdoOrganizationUrl? organization)
    {
        string? name = ReadOrganization(candidate, hostedEndpoint: false);
        organization = name is null ? null : new AdoOrganizationUrl(
            candidate!.Host == CloudHost ? new Uri(CreateCloudAddress(name)) : new Uri(candidate.GetLeftPart(UriPartial.Authority)),
            name);
        return organization is not null;
    }

    /// <summary>
    /// Tells whether an API address belongs to this organization, on either of its host forms.
    /// </summary>
    /// <remarks>
    /// The token of an organization is sent to an admitted address only. Both the addresses Epic builds and the
    /// addresses the SDK takes from the locations that Azure DevOps reports pass through this check.
    /// </remarks>
    /// <param name="address">The address of a request. May be <see langword="null"/>.</param>
    /// <returns>
    /// <see langword="true"/> for an absolute HTTPS address on the default port, without user information or
    /// fragment, whose host and first path segment name this organization; otherwise <see langword="false"/>.
    /// </returns>
    internal bool Admits(Uri? address)
    {
        if (address is null || !address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort
            || address.UserInfo.Length != 0 || address.Fragment.Length != 0)
        {
            return false;
        }

        string? path = address.Host == CloudHost
            ? address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() : null;
        var endpoint = new Uri(address.GetLeftPart(UriPartial.Authority) + "/" + path);
        return TryCreate(endpoint, out AdoOrganizationUrl? owner) && owner.Key == Key;
    }

    /// <summary>
    /// Requires a literal organization name and returns a base URI for hosted API routes.
    /// </summary>
    internal static Uri? NormalizeHostedEndpoint(Uri? address) =>
        ReadOrganization(address, hostedEndpoint: true) is { } name
        && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            ? new Uri(CreateKey(name) + "/") : null;

    private static string? ReadOrganization(Uri? candidate, bool hostedEndpoint)
    {
        if (candidate is null || !candidate.IsAbsoluteUri || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort || candidate.UserInfo.Length != 0
            || candidate.Query.Length != 0 || candidate.Fragment.Length != 0)
        {
            return null;
        }

        string path = candidate.AbsolutePath.Trim('/');
        if (candidate.Host.Equals(CloudHost, StringComparison.OrdinalIgnoreCase))
        {
            if (path.Length == 0 || path.Contains('/', StringComparison.Ordinal))
            {
                return null;
            }

            return hostedEndpoint ? path : Uri.UnescapeDataString(path);
        }

        bool legacyRoot = hostedEndpoint ? candidate.AbsolutePath == "/" : path.Length == 0;
        return legacyRoot && IsLegacyHost(candidate.Host) ? candidate.Host[..^LegacyHostSuffix.Length] : null;
    }

    /// <summary>
    /// Builds the address of an organization on <c>dev.azure.com</c> from its name.
    /// </summary>
    internal static string CreateCloudAddress(string name) => CloudAddress + Uri.EscapeDataString(name);

    /// <summary>
    /// Tells whether a host is one organization below <c>visualstudio.com</c>, and not the domain itself or a
    /// host nested deeper.
    /// </summary>
    internal static bool IsLegacyHost(string host) =>
        host.Length > LegacyHostSuffix.Length
        && host.EndsWith(LegacyHostSuffix, StringComparison.OrdinalIgnoreCase)
        && !host.AsSpan(0, host.Length - LegacyHostSuffix.Length).Contains('.');

    [SuppressMessage("Globalization", "CA1308:Normalize strings to uppercase",
        Justification = "The key is stored by Reviews in lower case. Changing its case would orphan every stored pull request.")]
    private static string CreateKey(string name) => CreateCloudAddress(name.ToLowerInvariant());
}
