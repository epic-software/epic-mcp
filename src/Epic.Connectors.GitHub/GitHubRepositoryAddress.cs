using System.Diagnostics.CodeAnalysis;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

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
    internal const string Host = GitHubOrigin.Host;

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


    internal string OrganizationUrl => GetOrganizationUrl(Owner);

    /// <summary>
    /// Gets the one spelling of the repository that a credential is asked for, whatever the checkout wrote.
    /// </summary>
    /// <value>The HTTPS address of the repository in lower case, without a <c>.git</c> suffix.</value>
    internal Uri CredentialOrigin => new(OrganizationUrl + "/" + Repository.ToLowerInvariant());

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
        address = GitHubOrigin.TryParse(origin, out GitHubOrigin? named) ? new(named.Owner, named.Repository) : null;
        return address is not null;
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

    /// <summary>
    /// Gets the spelling of an account that a credential is asked for when a call addresses no repository.
    /// </summary>
    /// <param name="account">A valid owner name.</param>
    internal static Uri GetAccountCredentialOrigin(string account) => new(GetOrganizationUrl(account));

    /// <summary>
    /// Accepts the characters GitHub allows in an owner or repository name, and no dot segment.
    /// </summary>
    internal static bool IsValidSegment(string value) => GitHubOrigin.IsValidSegment(value);
}
