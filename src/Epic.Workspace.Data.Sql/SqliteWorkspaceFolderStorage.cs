using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Retains the folder of a workspace on its row in SQLite.
/// </summary>
/// <remarks>
/// A workspace outside the operator's limit has no folder here: it is not found and cannot be saved.
/// The folders of the other workspaces are read across that limit, because all workspaces share the
/// host's disk; only their text is returned, never which workspace holds it. Instances hold no mutable
/// state and are safe for concurrent calls.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit applied to every operation.</param>
/// <param name="files">Admits folders using the host filesystem while the writer lock is held.</param>
/// <param name="clock">Determines whether an admitted checkout operation still holds its lease.</param>
internal sealed class SqliteWorkspaceFolderStorage(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access, IWorkspaceFolderFiles files, TimeProvider clock)
    : IWorkspaceFolderStorage
{
    /// <inheritdoc/>
    public StoredWorkspaceFolder? Find(Guid workspaceId, CancellationToken cancellationToken) => access.Allows(workspaceId)
        ? unitOfWork.Read(db =>
        {
            var workspaces = new WorkspaceStore(db);
            return workspaces.FindInOrganization(workspaceId, WorkspaceCatalogScope.OrganizationId) is { } row
                ? new StoredWorkspaceFolder(row.Folder, workspaces.HasManagedCheckout(workspaceId))
                : null;
        }, cancellationToken)
        : null;

    /// <inheritdoc/>
    public string[] OtherFolders(Guid workspaceId, CancellationToken cancellationToken) => access.Allows(workspaceId)
        ? unitOfWork.Read(db => new WorkspaceStore(db).OtherFolders(workspaceId, cancellationToken), cancellationToken)
        : [];

    /// <inheritdoc/>
    /// <remarks>The writer lock serializes the checks with the update, so they hold when the row is written.</remarks>
    public bool Save(Guid workspaceId, WorkspaceLayout? layout, CancellationToken cancellationToken) => access.Allows(workspaceId)
        && unitOfWork.Write(db =>
        {
            var workspaces = new WorkspaceStore(db);
            WorkspaceRow? row = workspaces.FindInOrganization(workspaceId, WorkspaceCatalogScope.OrganizationId);
            if (row is null)
            {
                return false;
            }

            bool moving = !string.Equals(row.Folder, layout?.Folder, WorkspaceLayout.NameComparison);
            DateTimeOffset now = clock.GetUtcNow();
            if (moving && (db.WorkspaceCheckoutLinks.Any(link => link.WorkspaceId == workspaceId)
                || db.WorkspaceCheckoutDeletions.Any(deletion => deletion.WorkspaceId == workspaceId)
                || db.WorkspaceCheckoutOperations.Any(operation => operation.WorkspaceId == workspaceId && operation.Failure == null
                    && operation.HeartbeatUtc >= now - CheckoutOperation.Lease)))
            {
                return false;
            }

            bool refused = layout is null
                ? workspaces.HasManagedCheckout(workspaceId)
                : !files.TryEnsureLayout(layout, workspaces.OtherFolders(workspaceId, cancellationToken), cancellationToken);
            if (refused)
            {
                return false;
            }

            row.Folder = layout?.Folder;
            return true;
        }, cancellationToken);
}
