using Epic.Primitives;

namespace Epic.Reviews.Domain.Flag;

/// <summary>
/// Preserves the hosted repository observation that qualified a <see cref="Flag"/> at registration.
/// </summary>
/// <exception cref="InputRuleException">An identity component is absent, the endpoint is invalid, or the commit URL is outside the verified service or contains credentials, a query or a fragment.</exception>
public sealed record FlagHostedRepository(string Provider, string Organization, string NativeRepositoryId, Uri ServiceUrl, Uri? CommitUrl)
{
    /// <summary>
    /// Names the provider that owns the native identity.
    /// </summary>
    public string Provider { get; } = DomainGuard.Text(Provider, nameof(Provider));

    /// <summary>
    /// Retains the organization observed alongside the native identity.
    /// </summary>
    public string Organization { get; } = DomainGuard.Text(Organization, nameof(Organization));

    /// <summary>
    /// Identifies the repository even when its locator changes.
    /// </summary>
    public string NativeRepositoryId { get; } = DomainGuard.Text(NativeRepositoryId, nameof(NativeRepositoryId));

    /// <summary>
    /// Scopes the provider observation to the service that answered.
    /// </summary>
    public Uri ServiceUrl { get; } = RequireServiceUrl(ServiceUrl);

    /// <summary>
    /// Preserves the validated browser URL for the commit in this repository observation.
    /// </summary>
    public Uri? CommitUrl { get; } = RequireCommitUrl(ServiceUrl, CommitUrl);

    /// <summary>
    /// Keeps an optional browser link only when it belongs to the verified service and names the reviewed commit.
    /// </summary>
    public static Uri? CommitUrlFor(Uri serviceUrl, Uri? candidate, string commit) =>
        candidate is not null && IsWithinService(serviceUrl, candidate)
            && candidate.AbsolutePath.EndsWith($"/commit/{commit}", StringComparison.OrdinalIgnoreCase) ? candidate : null;

    private static Uri? RequireCommitUrl(Uri serviceUrl, Uri? commitUrl)
    {
        if (commitUrl is null)
        {
            return null;
        }

        if (!IsWithinService(serviceUrl, commitUrl))
        {
            throw new InputRuleException("Supply a commit URL within the verified service endpoint.", nameof(commitUrl));
        }

        return commitUrl;
    }

    private static bool IsWithinService(Uri serviceUrl, Uri candidate) => SourceIdentity.IsWithinHttpsEndpoint(serviceUrl, candidate);

    private static Uri RequireServiceUrl(Uri serviceUrl)
    {
        ArgumentNullException.ThrowIfNull(serviceUrl);
        if (!SourceIdentity.IsCleanHttps(serviceUrl))
        {
            throw new InputRuleException("Supply an HTTPS service endpoint without credentials, a query, or a fragment.", nameof(serviceUrl));
        }

        return serviceUrl;
    }
}
