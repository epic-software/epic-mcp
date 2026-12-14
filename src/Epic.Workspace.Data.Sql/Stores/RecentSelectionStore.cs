using Epic.Workspace.Data.Sql.Rows;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Looks up and stages the most recent workspace selection of a host account.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class RecentSelectionStore(WorkspaceDbContext db)
{
    /// <summary>
    /// Finds the selection of one host account.
    /// </summary>
    /// <param name="organizationId">The organization the selection belongs to.</param>
    /// <param name="authority">The provider and account namespace, or empty for the installation.</param>
    /// <returns>The row, or null when nothing is retained. Inside a write the row is tracked.</returns>
    internal WorkspaceRecentSelectionRow? Find(Guid organizationId, string authority) =>
        db.WorkspaceRecentSelections.SingleOrDefault(row => row.OrganizationId == organizationId && row.Authority == authority);

    /// <summary>
    /// Stages a first selection.
    /// </summary>
    /// <param name="selection">The row to add.</param>
    /// <remarks>Call it under the writer lock, after <see cref="Find"/> said nothing is retained.</remarks>
    internal void Add(WorkspaceRecentSelectionRow selection) => db.WorkspaceRecentSelections.Add(selection);
}
