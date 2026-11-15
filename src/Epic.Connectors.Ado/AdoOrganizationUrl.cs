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
    /// Gets the address of the organization as it was given, which is the address the connection uses.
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
        organization = null;
        if (candidate is null || !candidate.IsAbsoluteUri || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort || candidate.UserInfo.Length != 0
            || candidate.Query.Length != 0 || candidate.Fragment.Length != 0)
        {
            return false;
        }

        string[] segments = candidate.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (candidate.Host.Equals(CloudHost, StringComparison.OrdinalIgnoreCase))
        {
            if (segments.Length == 1)
            {
                organization = new AdoOrganizationUrl(candidate, Uri.UnescapeDataString(segments[0]));
            }
        }
        else if (IsLegacyHost(candidate.Host) && segments.Length == 0)
        {
            organization = new AdoOrganizationUrl(candidate, candidate.Host[..^LegacyHostSuffix.Length]);
        }

        return organization is not null;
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
