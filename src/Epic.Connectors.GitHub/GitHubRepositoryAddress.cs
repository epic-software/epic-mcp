namespace Epic.Connectors.GitHub;

/// <summary>
/// Restricts credential use to GitHub origins with an unambiguous repository path.
/// </summary>
public sealed record GitHubRepositoryAddress(string Owner, string Repository)
{
    /// <summary>
    /// Accepts GitHub HTTPS and SSH clone URLs without accepting lookalike hosts.
    /// </summary>
    public static GitHubRepositoryAddress? Parse(string origin)
    {
        if (string.IsNullOrWhiteSpace(origin))
        {
            return null;
        }

        if (origin.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
        {
            origin = "ssh://git@github.com/" + origin["git@github.com:".Length..];
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri) ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.Scheme == "https" && uri.IsDefaultPort || uri.Scheme == "ssh" && (uri.Port is -1 or 22)))
        {
            return null;
        }
        // Uri normalizes dot segments; reject them in the original path before trusting its parsed form.
        var raw = origin[(origin.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var slash = raw.IndexOf('/');
        if (slash < 0)
        {
            return null;
        }

        var rawParts = raw[(slash + 1)..].TrimEnd('/').Split('/');
        if (rawParts.Length != 2 || rawParts.Any(part => !ValidSegment(Uri.UnescapeDataString(part))))
        {
            return null;
        }

        var parts = uri.AbsolutePath.TrimEnd('/').Split('/');
        if (parts.Length != 3)
        {
            return null;
        }

        var owner = Uri.UnescapeDataString(parts[1]);
        var repository = Uri.UnescapeDataString(parts[2]);
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repository = repository[..^4];
        }

        return ValidSegment(owner) && ValidSegment(repository) ? new(owner, repository) : null;
    }

    internal string ApiPath => $"repos/{Uri.EscapeDataString(Owner)}/{Uri.EscapeDataString(Repository)}";

    internal static bool ValidSegment(string value) => !string.IsNullOrEmpty(value) && value is not "." and not ".." &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
