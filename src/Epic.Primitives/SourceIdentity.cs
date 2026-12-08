using System.Diagnostics.CodeAnalysis;

namespace Epic.Primitives;

/// <summary>
/// Defines Git object syntax and HTTPS scope independently of the provider or consuming module.
/// </summary>
public static class SourceIdentity
{
    /// <summary>
    /// Accepts only full hexadecimal SHA-1 and SHA-256 object names.
    /// </summary>
    public static bool IsFullGitObjectId([NotNullWhen(true)] string? value) =>
        value is { Length: 40 or 64 } && value.All(char.IsAsciiHexDigit);

    /// <summary>
    /// Admits only absolute HTTPS addresses without credentials, queries or fragments.
    /// </summary>
    public static bool IsCleanHttps([NotNullWhen(true)] Uri? address) =>
        address is { IsAbsoluteUri: true, Scheme: "https", Host.Length: > 0, UserInfo.Length: 0, Query.Length: 0, Fragment.Length: 0 };

    /// <summary>
    /// Requires a clean HTTPS candidate under the owner's directory, including its final path segment.
    /// </summary>
    public static bool IsWithinHttpsEndpoint(Uri endpoint, Uri candidate)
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
