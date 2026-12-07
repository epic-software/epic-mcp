using System.Reflection;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp.Host;

/// <summary>
/// Names this server and its version to MCP clients.
/// </summary>
/// <remarks>
/// A client shows this identity in its server list, its logs and its bug reports, and on the 2026-07-28 revision
/// it travels with every result. The version is the release a person installed when the installer recorded
/// one, because a stable release is the promoted package of a beta and its files cannot carry the stable tag.
/// Otherwise it is the version the build stamped on this assembly.
/// </remarks>
public static partial class ServerIdentity
{
    /// <summary>
    /// The name clients register and address this server by.
    /// </summary>
    public const string Name = "epic";

    /// <summary>
    /// The file the installers write next to the host with the tag of the installed release.
    /// </summary>
    public const string ReleaseFileName = "VERSION";

    /// <summary>
    /// The version reported when neither an installed release nor a stamped assembly version is known.
    /// </summary>
    public const string UnknownVersion = "0.0.0-dev";

    // A release tag or a semantic version: nothing a client could mistake for markup or a path.
    [GeneratedRegex(@"^[0-9A-Za-z][0-9A-Za-z.+\-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionText();

    /// <summary>
    /// Builds the identity of the running host.
    /// </summary>
    /// <returns>The name, title, version, description and website sent in the handshake.</returns>
    public static Implementation Create() => Create(ReadRelease(AppContext.BaseDirectory),
        typeof(ServerIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    /// <summary>
    /// Builds the identity from the two places a version can come from.
    /// </summary>
    /// <param name="installedRelease">Text of the installer's release file, or null when the host was not installed.</param>
    /// <param name="stampedVersion">Informational version of the host assembly, or null when the build set none.</param>
    /// <returns>The name, title, version, description and website sent in the handshake.</returns>
    public static Implementation Create(string? installedRelease, string? stampedVersion) => new()
    {
        Name = Name,
        Title = "Epic",
        Version = ResolveVersion(installedRelease, stampedVersion),
        Description = "Local project context for a coding agent: review changes, keep accepted observations as findings and keep project knowledge close to the code.",
        WebsiteUrl = "https://github.com/epic-software/epic-mcp"
    };

    /// <summary>
    /// Chooses the version a client is told.
    /// </summary>
    /// <param name="installedRelease">Text of the installer's release file, or null when the host was not installed.</param>
    /// <param name="stampedVersion">Informational version of the host assembly, or null when the build set none.</param>
    /// <returns>
    /// The installed release tag without its leading <c>v</c>; otherwise the stamped version with its commit
    /// shortened to twelve characters; otherwise <see cref="UnknownVersion"/>. Text that is not a version is ignored.
    /// </returns>
    public static string ResolveVersion(string? installedRelease, string? stampedVersion)
    {
        string? release = installedRelease?.Trim();
        if (release is not null && VersionText().IsMatch(release))
        {
            return release.Length > 1 && release[0] == 'v' && char.IsAsciiDigit(release[1]) ? release[1..] : release;
        }

        string? stamped = stampedVersion?.Trim();
        if (stamped is null || !VersionText().IsMatch(stamped))
        {
            return UnknownVersion;
        }

        // The SDK appends the full commit as build metadata; twelve characters identify it without the bulk.
        int metadata = stamped.IndexOf('+', StringComparison.Ordinal);
        return metadata >= 0 && stamped.Length - metadata - 1 > 12 ? stamped[..(metadata + 13)] : stamped;
    }

    private static string? ReadRelease(string directory)
    {
        try
        {
            string path = Path.Combine(directory, ReleaseFileName);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unreadable release file must not stop the host; the stamped version still identifies the build.
            return null;
        }
    }
}
