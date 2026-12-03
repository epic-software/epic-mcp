namespace Epic.Reviews.Domain.Flag;

/// <summary>
/// Preserves the hosted repository observation that qualified a <see cref="Flag"/> at registration.
/// </summary>
/// <exception cref="ArgumentException">An identity component is absent or the endpoint is invalid.</exception>
public sealed record FlagHostedRepository(string Provider, string Organization, string NativeRepositoryId, Uri ServiceUrl)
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

    private static Uri RequireServiceUrl(Uri serviceUrl)
    {
        ArgumentNullException.ThrowIfNull(serviceUrl);
        if (!serviceUrl.IsAbsoluteUri || serviceUrl.Scheme != Uri.UriSchemeHttps || serviceUrl.Host.Length == 0
            || serviceUrl.UserInfo.Length != 0 || serviceUrl.Query.Length != 0 || serviceUrl.Fragment.Length != 0)
        {
            throw new ArgumentException("Supply an HTTPS service endpoint without credentials, a query, or a fragment.", nameof(serviceUrl));
        }

        return serviceUrl;
    }
}
