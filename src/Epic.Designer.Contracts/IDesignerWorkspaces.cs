namespace Epic.Designer.Contracts;

/// <summary>
/// Lists the workspaces that Designer can use in one storage.
/// </summary>
/// <remarks>
/// A PC that is connected to a host registers the workspaces of the host under <see cref="DesignerStorage.Connected"/>.
/// The workspaces of the database on a PC come from the workspace catalogue of that PC. The two lists can differ: a
/// workspace of the host need not be registered on the PC.
/// </remarks>
public interface IDesignerWorkspaces
{
    /// <summary>
    /// Reads the workspaces of the storage.
    /// </summary>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The workspaces, each once.</returns>
    /// <exception cref="DesignerStorageException">The storage could not be read, or it does not list its workspaces.</exception>
    Task<DesignerWorkspaceCatalog> ListWorkspacesAsync(CancellationToken cancellationToken);
}

/// <summary>
/// The workspaces that Designer can use in one storage, as a host answers them at its catalogue route.
/// </summary>
/// <param name="Workspaces">The workspaces. No ID is there twice.</param>
public sealed record DesignerWorkspaceCatalog(DesignerWorkspaceEntry[] Workspaces);

/// <summary>
/// One workspace that Designer can use.
/// </summary>
/// <param name="Id">The ID of the workspace, which every other Designer read takes.</param>
/// <param name="Code">The short code of the workspace.</param>
/// <param name="Name">The display name of the workspace.</param>
public sealed record DesignerWorkspaceEntry(Guid Id, string Code, string Name);
