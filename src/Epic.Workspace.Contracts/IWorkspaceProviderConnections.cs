namespace Epic.Workspace.Contracts;

/// <summary>
/// Resolves an approved provider endpoint without requiring permission to register one.
/// </summary>
public interface IWorkspaceProviderConnectionReader
{
    /// <summary>
    /// Returns an endpoint of the workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace that must use the endpoint.</param>
    /// <param name="connectionId">The identity of the endpoint.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The endpoint, or <see langword="null"/> when the workspace is unknown or outside the operator's limit,
    /// or when the endpoint is unknown or belongs to another workspace only.
    /// </returns>
    /// <exception cref="WorkspaceStorageException">The endpoints cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    WorkspaceProviderConnection? Find(Guid workspaceId, Guid connectionId, CancellationToken cancellationToken);
}

/// <summary>
/// Exposes the provider endpoints of a workspace without adopting a working checkout as an evidence source.
/// </summary>
/// <remarks>
/// An endpoint belongs to the workspaces that registered it and to a workspace whose repository is hosted on
/// it. Two workspaces that register the same provider and address share one endpoint identity, and each sees
/// it only after its own registration. No workspace sees or uses an endpoint of another workspace.
/// </remarks>
public interface IWorkspaceProviderConnections : IWorkspaceProviderConnectionReader
{
    /// <summary>
    /// Lists the endpoints of an authorized workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace whose endpoints are requested.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The endpoints of the workspace, ordered by address. Empty when the workspace has none, is unknown or
    /// is outside the operator's limit.
    /// </returns>
    /// <exception cref="WorkspaceStorageException">The endpoints cannot be read.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    WorkspaceProviderConnection[] List(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Admits an endpoint for the selected workspace. Registering it again changes nothing.
    /// </summary>
    /// <param name="workspaceId">The workspace that will use the endpoint.</param>
    /// <param name="provider">The provider under its stored name: GitHub or AzureDevOps.</param>
    /// <param name="serviceUrl">The address of the provider service. A trailing slash is ignored.</param>
    /// <param name="cancellationToken">Cancels the registration until it is committed.</param>
    /// <returns>
    /// The endpoint as the workspace uses it, or <see langword="null"/> when the workspace is unknown or
    /// outside the operator's limit. Its identity is the one other workspaces have for the same provider and
    /// address.
    /// </returns>
    /// <exception cref="WorkspaceStorageException">
    /// The registration was rejected, or its commit could not be confirmed.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled.</exception>
    WorkspaceProviderConnection? Register(Guid workspaceId, string provider, Uri serviceUrl, CancellationToken cancellationToken);

}

/// <summary>
/// Supplies endpoint identity and routing independently of an authorized checkout.
/// </summary>
/// <param name="Id">The identity of the endpoint.</param>
/// <param name="WorkspaceId">The workspace that uses the endpoint and for which it was resolved.</param>
/// <param name="Provider">The provider under its stored name.</param>
/// <param name="ServiceUrl">The address of the provider service.</param>
public sealed record WorkspaceProviderConnection(Guid Id, Guid WorkspaceId, string Provider, Uri ServiceUrl);
