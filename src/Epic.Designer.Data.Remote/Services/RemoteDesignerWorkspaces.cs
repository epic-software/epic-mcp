using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The workspaces that the host serves to the signed-in person, read at its catalogue route.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerWorkspaces(DesignerHost host) : IDesignerWorkspaces
{
    /// <inheritdoc />
    /// <remarks>A host that does not list its workspaces fails the read as unavailable storage, with <see cref="DesignerHost.CatalogNotOffered"/>.</remarks>
    public Task<DesignerWorkspaceCatalog> ListWorkspacesAsync(CancellationToken cancellationToken) => host.ReadCatalogAsync(cancellationToken);
}
