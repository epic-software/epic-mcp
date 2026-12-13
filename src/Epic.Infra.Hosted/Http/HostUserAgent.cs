using System.Net.Http.Headers;
using System.Reflection;
using System.Text.RegularExpressions;

namespace Epic.Infra.Hosted.Http;

/// <summary>
/// Names local Epic and its build to the host in the <c>User-Agent</c> header of a request.
/// </summary>
/// <remarks>
/// The operator of a host reads it to see which local Epic sent a request, for example one from before a change of
/// the contract. It holds the name of the program and the version that the build stamped on this assembly, and
/// nothing about the person, the PC or the installation. A host may ignore it.
/// </remarks>
internal static partial class HostUserAgent
{
    /// <summary>
    /// The name of the program that a person installs as local Epic.
    /// </summary>
    internal const string Product = "Epic.Mcp.Host";

    /// <summary>
    /// The version that is sent when the build stamped none that can be sent.
    /// </summary>
    internal const string UnknownVersion = "0.0.0-dev";

    // A semantic version, with or without build metadata: every character is allowed in a product version.
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z.+\-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    /// <summary>
    /// The header value of the running build.
    /// </summary>
    internal static ProductInfoHeaderValue Value { get; } =
        Create(typeof(HostUserAgent).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// Builds the header value from the version of a build.
    /// </summary>
    /// <param name="stampedVersion">The informational version of the assembly, or null when the build set none.</param>
    /// <returns>The program name with the version of <see cref="Version"/>.</returns>
    internal static ProductInfoHeaderValue Create(string? stampedVersion) => new(Product, Version(stampedVersion));

    /// <summary>
    /// Chooses the version that a host is told.
    /// </summary>
    /// <param name="stampedVersion">The informational version of the assembly, or null when the build set none.</param>
    /// <returns>
    /// The stamped version with its commit shortened to twelve characters. <see cref="UnknownVersion"/> when there is
    /// none or when it is not the text of a version.
    /// </returns>
    internal static string Version(string? stampedVersion)
    {
        string? stamped = stampedVersion?.Trim();
        if (stamped is null || !VersionText().IsMatch(stamped))
        {
            return UnknownVersion;
        }

        // The SDK appends the full commit as build metadata. Twelve characters identify it.
        int metadata = stamped.IndexOf('+', StringComparison.Ordinal);
        return metadata >= 0 && stamped.Length - metadata - 1 > 12 ? stamped[..(metadata + 13)] : stamped;
    }
}
