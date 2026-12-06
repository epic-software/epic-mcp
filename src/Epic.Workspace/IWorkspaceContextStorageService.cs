using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Keeps context binding policy independent of its persistence adapter.
/// </summary>
public interface IWorkspaceContextStorageService
{
    /// <summary>
    /// Reads candidate bindings together so resolution uses one retained view.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="references">The current thread and project references.</param>
    /// <param name="cancellationToken">Cancels before and after storage reads.</param>
    /// <returns>Only matching bindings in the requested organization.</returns>
    /// <exception cref="WorkspaceStorageException">The context binding store cannot be read.</exception>
    WorkspaceContextBinding[] Read(Guid organizationId, WorkspaceContextReference[] references, CancellationToken cancellationToken);

    /// <summary>
    /// Commits a binding and initializes an absent project default atomically.
    /// </summary>
    /// <param name="binding">The explicit binding to insert or replace.</param>
    /// <param name="projectDefault">An optional default to insert only when its context has no binding.</param>
    /// <param name="cancellationToken">Cancels before commit, leaving both bindings unchanged.</param>
    void Link(WorkspaceContextBinding binding, WorkspaceContextBinding? projectDefault, CancellationToken cancellationToken);

    /// <summary>
    /// Removes only the selected binding so other overrides remain intact.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="reference">The exact external context to unlink.</param>
    /// <param name="cancellationToken">Cancels before the change commits.</param>
    void Unlink(Guid organizationId, WorkspaceContextReference reference, CancellationToken cancellationToken);
}
