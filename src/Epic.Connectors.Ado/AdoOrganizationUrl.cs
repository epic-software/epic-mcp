using System.Diagnostics.CodeAnalysis;

namespace Epic.Connectors.Ado;

/// <summary>
/// Identifies an Azure DevOps Services organization that may receive the access token.
/// </summary>
internal sealed class AdoOrganizationUrl
{
    private const string CloudHost = "dev.azure.com";
    private const string LegacyHostSuffix = ".visualstudio.com";

    private AdoOrganizationUrl(Uri value) => Value = value;

    /// <summary>
    /// Gets the validated organization URL.
    /// </summary>
    internal Uri Value { get; }

    /// <summary>
    /// Accepts only HTTPS organization URLs on Azure DevOps Services hosts.
    /// </summary>
    internal static bool TryCreate(Uri? candidate, [NotNullWhen(true)] out AdoOrganizationUrl? organization)
    {
        organization = null;
        if (candidate is null || !candidate.IsAbsoluteUri || candidate.Scheme != Uri.UriSchemeHttps
            || !candidate.IsDefaultPort || candidate.UserInfo.Length != 0
            || candidate.Query.Length != 0 || candidate.Fragment.Length != 0)
        {
            return false;
        }

        int segments = candidate.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
        bool trusted = candidate.Host.Equals(CloudHost, StringComparison.OrdinalIgnoreCase)
            ? segments == 1
            : IsLegacyHost(candidate.Host) && segments == 0;
        if (trusted)
        {
            organization = new AdoOrganizationUrl(candidate);
        }

        return trusted;
    }

    private static bool IsLegacyHost(string host) =>
        host.Length > LegacyHostSuffix.Length
        && host.EndsWith(LegacyHostSuffix, StringComparison.OrdinalIgnoreCase)
        && !host.AsSpan(0, host.Length - LegacyHostSuffix.Length).Contains('.');
}
