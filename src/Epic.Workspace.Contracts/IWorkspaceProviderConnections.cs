namespace Epic.Workspace.Contracts;

/// <summary>
/// Resolves an approved provider endpoint without requiring permission to register one.
/// </summary>
public interface IWorkspaceProviderConnectionReader
{
    /// <summary>
    /// Returns the endpoint after resolving its organization scope.
    /// </summary>
    WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken);
}

/// <summary>
/// Exposes provider endpoints and hosted checkout links without adopting a working checkout as an evidence source.
/// </summary>
public interface IWorkspaceProviderConnections : IWorkspaceProviderConnectionReader
{
    /// <summary>
    /// Lists endpoints in an authorized workspace's organization.
    /// </summary>
    WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Admits an endpoint once for the selected workspace's organization.
    /// </summary>
    WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken);

}

/// <summary>
/// Supplies endpoint identity and routing independently of an authorized checkout.
/// </summary>
public sealed record WorkspaceProviderConnection(Guid Id, Guid WorkspaceId, string Provider, Uri ServiceUrl);
