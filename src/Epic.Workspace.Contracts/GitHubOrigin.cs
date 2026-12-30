using System.Diagnostics.CodeAnalysis;

namespace Epic.Workspace.Contracts;

/// <summary>
/// Holds what a Git origin on github.com names: an owner and a repository.
/// </summary>
/// <remarks>
/// The reader of a typed address and the GitHub connector both read an origin here, so both take the same names
/// from it. The reader refuses some forms first that a remote of a checkout may have. The checks read only the
/// text and never contact the service.
/// </remarks>
/// <param name="Owner">The account or organization, in the casing of the origin.</param>
/// <param name="Repository">The name of the repository, without a <c>.git</c> suffix.</param>
internal sealed record GitHubOrigin(string Owner, string Repository)
{
    internal const string Host = "github.com";

    private const string ScpPrefix = "git@" + Host + ":";

    /// <summary>
    /// Reads an HTTPS or SSH clone URL without accepting lookalike hosts.
    /// </summary>
    /// <param name="text">The Git origin. May be <see langword="null"/> or empty.</param>
    /// <param name="origin">What the origin names, or <see langword="null"/> when it is not accepted.</param>
    /// <returns>
    /// <see langword="true"/> when the origin is an HTTPS or SSH address on github.com with exactly an owner and a
    /// repository; otherwise <see langword="false"/>.
    /// </returns>
    internal static bool TryParse([NotNullWhen(true)] string? text, [NotNullWhen(true)] out GitHubOrigin? origin)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        string candidate = text.StartsWith(ScpPrefix, StringComparison.OrdinalIgnoreCase)
            ? "ssh://git@" + Host + "/" + text[ScpPrefix.Length..]
            : text;

        // The path checks below refuse a query and a fragment as well. Both stay on purpose.
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri)
            || !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase)
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
            || !HasSupportedTransport(uri))
        {
            return false;
        }

        // Uri normalizes dot segments; reject them in the original path before trusting its parsed form.
        string raw = candidate[(candidate.IndexOf("://", StringComparison.Ordinal) + 3)..];
        int slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
        {
            return false;
        }

        string[] rawParts = raw[(slash + 1)..].TrimEnd('/').Split('/');
        if (rawParts.Length != 2 || rawParts.Any(part => !IsValidSegment(Uri.UnescapeDataString(part))))
        {
            return false;
        }

        // The parsed path is counted as well as the original one on purpose: neither is trusted alone.
        string[] parts = uri.AbsolutePath.TrimEnd('/').Split('/');
        if (parts.Length != 3)
        {
            return false;
        }

        string owner = Uri.UnescapeDataString(parts[1]);
        string repository = Uri.UnescapeDataString(parts[2]);
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repository = repository[..^4];
        }

        // The owner was checked in the original path. The name is another one without its suffix. A ".git" ending
        // is read as the suffix of a clone address, so a name is never taken to end in ".git" itself.
        if (!IsValidSegment(repository) || repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        origin = new(owner, repository);
        return true;
    }

    /// <summary>
    /// Accepts the characters GitHub allows in an owner or repository name, and no dot segment.
    /// </summary>
    internal static bool IsValidSegment(string value) =>
        !string.IsNullOrEmpty(value)
        && value is not "." and not ".."
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');

    /// <summary>
    /// Accepts HTTPS on its default port, and SSH on its default port.
    /// </summary>
    private static bool HasSupportedTransport(Uri uri) =>
        (uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort)
        || (uri.Scheme == Uri.UriSchemeSsh && uri.Port is -1 or 22);
}
