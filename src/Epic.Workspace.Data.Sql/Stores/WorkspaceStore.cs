using Epic.Workspace.Data.Sql.Rows;
using Microsoft.EntityFrameworkCore;

namespace Epic.Workspace.Data.Sql.Stores;

/// <summary>
/// Looks up, lists and stages workspaces, with their checkouts where an operation needs them.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class WorkspaceStore(WorkspaceDbContext db)
{
    /// <summary>
    /// Finds one workspace.
    /// </summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <returns>The row, or null when no workspace has this identity.</returns>
    internal WorkspaceRow? Find(Guid workspaceId) => db.Workspaces.SingleOrDefault(row => row.WorkspaceId == workspaceId);

    /// <summary>
    /// Finds one workspace with its checkouts and their repositories.
    /// </summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <returns>The row with its checkouts, or null when no workspace has this identity.</returns>
    internal WorkspaceRow? FindWithCheckouts(Guid workspaceId) => db.Workspaces
        .Include(row => row.Checkouts)
        .ThenInclude(checkout => checkout.Repository)
        .SingleOrDefault(row => row.WorkspaceId == workspaceId);

    /// <summary>
    /// Lists workspaces by name.
    /// </summary>
    /// <param name="organizationId">The organization to list for, or null for every organization.</param>
    /// <param name="permitted">The only workspaces the host may see, or null when it may see all.</param>
    /// <param name="cancellationToken">Cancels enumeration between rows.</param>
    /// <returns>The workspaces in name order, then identity order. A workspace without checkouts is included.</returns>
    internal IEnumerable<WorkspaceRow> List(Guid? organizationId, Guid[]? permitted, CancellationToken cancellationToken)
    {
        using IEnumerator<WorkspaceRow> reader = InNameOrder(Visible(organizationId, permitted)).GetEnumerator();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!reader.MoveNext())
            {
                yield break;
            }

            yield return reader.Current;
        }
    }

    /// <summary>
    /// Lists workspaces by name, each with its checkouts and their repositories.
    /// </summary>
    /// <param name="organizationId">The organization to list for.</param>
    /// <param name="permitted">The only workspaces the host may see, or null when it may see all.</param>
    /// <returns>
    /// The workspaces in name order, then identity order. The checkouts of each are in the order of their
    /// uppercase name. A workspace without checkouts is included.
    /// </returns>
    internal WorkspaceRow[] ListWithCheckouts(Guid organizationId, Guid[]? permitted) =>
        InNameOrder(Visible(organizationId, permitted)
            .Include(row => row.Checkouts.OrderBy(checkout => checkout.CheckoutNameKey))
            .ThenInclude(checkout => checkout.Repository))
            .ToArray();

    /// <summary>
    /// Stages a new workspace together with the checkouts and repositories its row carries.
    /// </summary>
    /// <param name="workspace">The workspace row with its checkouts.</param>
    /// <remarks>Call it under the writer lock, after <see cref="FindWithCheckouts"/> said the identity is free.</remarks>
    internal void Add(WorkspaceRow workspace) => db.Workspaces.Add(workspace);

    // The one place that applies the organization filter and the operator's workspace limit to a list.
    private IQueryable<WorkspaceRow> Visible(Guid? organizationId, Guid[]? permitted)
    {
        IQueryable<WorkspaceRow> workspaces = db.Workspaces;
        if (permitted is not null)
        {
            workspaces = workspaces.Where(row => permitted.Contains(row.WorkspaceId));
        }

        if (organizationId is { } organization)
        {
            workspaces = workspaces.Where(row => row.OrganizationId == organization);
        }

        return workspaces;
    }

    private static IOrderedQueryable<WorkspaceRow> InNameOrder(IQueryable<WorkspaceRow> workspaces) =>
        workspaces.OrderBy(row => row.Name).ThenBy(row => row.WorkspaceId);
}
