using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Retains the most recent workspace selection of each host account in SQLite.
/// </summary>
/// <remarks>
/// A selection outside the operator's limit is not returned and cannot be saved. A save replaces the
/// retained selection whatever it was, because the selection is a preference and discloses nothing.
/// Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit.</param>
internal sealed class SqliteWorkspaceRecentSelectionStorageService(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access)
    : IWorkspaceRecentSelectionStorageService
{
    // A key column cannot hold null, so a host without a context is retained under the empty authority.
    private const string Installation = "";

    /// <inheritdoc />
    public Guid? Read(Guid organizationId, string? authority, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return unitOfWork.Read<Guid?>(
            db => new RecentSelectionStore(db).Find(organizationId, authority ?? Installation) is { } retained
                && access.Allows(retained.WorkspaceId) ? retained.WorkspaceId : null,
            cancellationToken);
    }

    /// <inheritdoc />
    public void Save(Guid organizationId, string? authority, Guid workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!access.Allows(workspaceId))
        {
            throw new WorkspaceRuleException("The workspace is not available to this Epic host.", nameof(workspaceId));
        }

        unitOfWork.Write(db =>
        {
            var selections = new RecentSelectionStore(db);
            WorkspaceRecentSelectionRow? retained = selections.Find(organizationId, authority ?? Installation);
            if (retained is null)
            {
                selections.Add(new() { OrganizationId = organizationId, Authority = authority ?? Installation, WorkspaceId = workspaceId });
            }
            else
            {
                retained.WorkspaceId = workspaceId;
            }

            return true;
        }, cancellationToken);
    }
}
