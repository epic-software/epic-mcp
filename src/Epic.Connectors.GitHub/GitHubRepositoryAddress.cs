using System.Diagnostics.CodeAnalysis;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub;

/// <summary>
/// Identifies one repository on github.com by its owner and name.
/// </summary>
/// <remarks>
/// An address exists only after <see cref="TryParse"/> accepted an origin, so credentials are used only for
/// GitHub origins with an unambiguous repository path. Instances are immutable and safe to share between threads.
/// </remarks>
public sealed record GitHubRepositoryAddress
{
    internal const string ProviderName = "github";
    internal const string Host = "github.com";

    private const string ScpPrefix = "git@" + Host + ":";

    private GitHubRepositoryAddress(string owner, string repository)
    {
        Owner = owner;
        Repository = repository;
    }

    /// <summary>
    /// Gets the account or organization that owns the repository, in the casing of the origin.
    /// </summary>
    /// <value>A non-empty name of ASCII letters, digits, hyphens, underscores and dots.</value>
    public string Owner { get; }

    /// <summary>
    /// Gets the repository name without a <c>.git</c> suffix.
    /// </summary>
    /// <value>A non-empty name of ASCII letters, digits, hyphens, underscores and dots.</value>
    public string Repository { get; }

    internal string ApiPath => $"repos/{Uri.EscapeDataString(Owner)}/{Uri.EscapeDataString(Repository)}";

    internal string OrganizationUrl => GetOrganizationUrl(Owner);

    /// <summary>
    /// Reads a GitHub HTTPS or SSH clone URL without accepting lookalike hosts.
    /// </summary>
    /// <param name="origin">The Git origin of a checkout. May be <see langword="null"/> or empty.</param>
    /// <param name="address">The repository the origin names, or <see langword="null"/> when it is not accepted.</param>
    /// <returns>
    /// <see langword="true"/> when the origin is an HTTPS or SSH address on github.com with exactly an owner and a
    /// repository; otherwise <see langword="false"/>.
    /// </returns>
    public static bool TryParse([NotNullWhen(true)] string? origin, [NotNullWhen(true)] out GitHubRepositoryAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        string candidate = origin.StartsWith(ScpPrefix, StringComparison.OrdinalIgnoreCase)
            ? "ssh://git@" + Host + "/" + origin[ScpPrefix.Length..]
            : origin;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            !uri.Host.Equals(Host, StringComparison.OrdinalIgnoreCase) ||
            uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            !(uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort || uri.Scheme == Uri.UriSchemeSsh && (uri.Port is -1 or 22)))
        {
            return false;
        }
        // Uri normalizes dot segments; reject them in the original path before trusting its parsed form.
        var raw = candidate[(candidate.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var slash = raw.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
        {
            return false;
        }

        var rawParts = raw[(slash + 1)..].TrimEnd('/').Split('/');
        if (rawParts.Length != 2 || rawParts.Any(part => !ValidSegment(Uri.UnescapeDataString(part))))
        {
            return false;
        }

        var parts = uri.AbsolutePath.TrimEnd('/').Split('/');
        if (parts.Length != 3)
        {
            return false;
        }

        var owner = Uri.UnescapeDataString(parts[1]);
        var repository = Uri.UnescapeDataString(parts[2]);
        if (repository.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repository = repository[..^4];
        }

        if (!ValidSegment(owner) || !ValidSegment(repository))
        {
            return false;
        }

        address = new(owner, repository);
        return true;
    }

    /// <summary>
    /// Refuses an unsupported origin before any credential lookup or provider request.
    /// </summary>
    internal static GitHubRepositoryAddress Require(string? origin) => TryParse(origin, out GitHubRepositoryAddress? address)
        ? address
        : throw new PullRequestAccessException("This checkout needs a GitHub origin remote.", PullRequestFailureKind.Validation);

    /// <summary>
    /// Keeps one spelling of the organization key that Reviews stores for a GitHub repository.
    /// </summary>
    internal static string GetOrganizationUrl(string owner) => "https://" + Host + "/" + owner.ToLowerInvariant();

    internal static bool ValidSegment(string value) => !string.IsNullOrEmpty(value) && value is not "." and not ".." &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.');
}
