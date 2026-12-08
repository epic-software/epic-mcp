namespace Epic.Workspace.Domain;

/// <summary>
/// Identifies which provider adapter handles hosted operations.
/// </summary>
public enum RemoteProvider
{
    /// <summary>
    /// Routes commands to GitHub.
    /// </summary>
    GitHub = 1,

    /// <summary>
    /// Routes commands to Azure DevOps.
    /// </summary>
    AzureDevOps = 2
}

/// <summary>
/// Gives the application a stable way to resolve a provider adapter and its credentials.
/// </summary>
public sealed class ProviderConnection
{
    /// <summary>
    /// Identifies the connection independently of its service address.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Restricts use of the connection to its owning organization.
    /// </summary>
    public Guid OrganizationId { get; }

    /// <summary>
    /// Selects the provider API implementation.
    /// </summary>
    public RemoteProvider Provider { get; }

    /// <summary>
    /// Identifies the service instance that receives API commands.
    /// </summary>
    public Uri ServiceUrl { get; }

    /// <summary>
    /// Registers a service instance that can be referenced by hosted operations.
    /// </summary>
    /// <param name="id">A nonempty connection identity.</param>
    /// <param name="organizationId">A nonempty owning organization identity.</param>
    /// <param name="provider">A defined provider routing value.</param>
    /// <param name="serviceUrl">An absolute HTTPS URL without user information, query or fragment.</param>
    /// <exception cref="WorkspaceRuleException">An identity is empty or the service URL violates the address policy.</exception>
    /// <exception cref="ArgumentNullException">The service URL is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The provider value is undefined.</exception>
    /// <remarks>Construction does not resolve credentials or verify that the service is reachable.</remarks>
    public ProviderConnection(Guid id, Guid organizationId, RemoteProvider provider, Uri serviceUrl)
    {
        Id = WorkspaceGuard.Identity(id, nameof(id));
        OrganizationId = WorkspaceGuard.Identity(organizationId, nameof(organizationId));
        if (!Enum.IsDefined(provider))
        {
            throw new ArgumentOutOfRangeException(nameof(provider));
        }

        ArgumentNullException.ThrowIfNull(serviceUrl);
        if (!serviceUrl.IsAbsoluteUri || serviceUrl.Scheme != Uri.UriSchemeHttps || serviceUrl.Host.Length == 0
            || serviceUrl.UserInfo.Length != 0 || serviceUrl.Query.Length != 0 || serviceUrl.Fragment.Length != 0)
        {
            throw new WorkspaceRuleException("Use an absolute HTTPS service URL without user information, query or fragment.", nameof(serviceUrl));
        }

        Provider = provider;
        ServiceUrl = serviceUrl;
    }

    /// <summary>
    /// Tells whether this connection reaches the provider that issued a repository identity.
    /// </summary>
    /// <param name="identity">A provider-resolved repository identity.</param>
    /// <returns>True when the provider key of the identity belongs to the provider of this connection.</returns>
    /// <remarks>
    /// A repository identity names its provider by the key the connectors use, <c>github</c> or <c>ado</c>.
    /// This is the one place that relates that key to <see cref="RemoteProvider"/>.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The identity is null.</exception>
    public bool Serves(RepositoryIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return (Provider, identity.Provider) is (RemoteProvider.GitHub, "github") or (RemoteProvider.AzureDevOps, "ado");
    }
}
