namespace Epic.Workspace.Contracts.WorkItems;

/// <summary>
/// Resolves a work item through a provider connection of a workspace.
/// </summary>
/// <remarks>
/// One implementation per provider. A failure is a <see cref="WorkspaceProviderException"/>, as for a
/// hosted repository.
/// </remarks>
public interface IWorkspaceWorkItemProvider
{
    /// <summary>
    /// The provider of the connections this adapter accepts, such as <c>AzureDevOps</c>.
    /// </summary>
    string Provider { get; }

    /// <summary>
    /// Confirms the identity of a work item and returns the metadata the connection may read.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="locator">The provider's own ID of the item, or its address at the provider.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<WorkspaceWorkItem> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken);
}

/// <summary>
/// Describes a work item as its provider knows it now.
/// </summary>
/// <param name="ExternalId">The provider's canonical ID of the item.</param>
/// <param name="DisplayKey">The key a person recognizes the item by.</param>
/// <param name="Title">The current title.</param>
/// <param name="Url">The address of the item at the provider.</param>
/// <param name="Organization">The provider organization that owns the item.</param>
public sealed record WorkspaceWorkItem(string ExternalId, string DisplayKey, string Title, Uri Url, string Organization);
