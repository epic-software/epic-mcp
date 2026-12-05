using Epic.Workspace.Data.Sql.Rows;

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
    /// Reads the retained checkout fields used to recognize a registration retry.
    /// </summary>
    internal HashSet<(string? Path, string Name, string? ShortName)> RegistrationCheckouts(
        Guid workspaceId, CancellationToken cancellationToken)
    {
        var query = db.WorkspaceRepositories.Where(row => row.WorkspaceId == workspaceId)
            .Select(row => new { row.CheckoutPath, row.CheckoutName, row.Repository!.ShortName });
        return CancellableRows.Read(query, cancellationToken)
            .Select(row => (row.CheckoutPath, row.CheckoutName, row.ShortName))
            .ToHashSet();
    }

    /// <summary>
    /// Lists workspaces by name, then identity, including workspaces without checkouts.
    /// </summary>
    internal IEnumerable<WorkspaceRow> List(Guid? organizationId, Guid[]? permitted, CancellationToken cancellationToken) =>
        CancellableRows.Read(InNameOrder(Visible(organizationId, permitted)), cancellationToken);

    /// <summary>
    /// Lists workspaces by name, each with its checkouts and their repositories.
    /// </summary>
    /// <param name="organizationId">The organization to list for.</param>
    /// <param name="permitted">The only workspaces the host may see, or null when it may see all.</param>
    /// <param name="cancellationToken">Cancels enumeration of the registrations.</param>
    /// <returns>
    /// The workspaces in name order, then identity order. The checkouts of each are in the order of their
    /// uppercase name. A workspace without checkouts is included.
    /// </returns>
    internal RegisteredWorkspace[] ListRegistered(Guid organizationId, Guid[]? permitted, CancellationToken cancellationToken)
    {
        IQueryable<WorkspaceRow> visible = Visible(organizationId, permitted);
        var workspaces = CancellableRows.Read(InNameOrder(visible)
            .Select(row => new { row.WorkspaceId, row.Code, row.Name }), cancellationToken).ToArray();
        var checkoutRows = db.WorkspaceRepositories
            .Where(checkout => visible.Select(workspace => workspace.WorkspaceId).Contains(checkout.WorkspaceId))
            .OrderBy(checkout => checkout.CheckoutNameKey)
            .Select(checkout => new
            {
                checkout.WorkspaceId,
                checkout.RepositoryId,
                checkout.CheckoutName,
                RepositoryName = checkout.Repository!.ShortName ?? checkout.CheckoutName
            });
        // A flat query exposes each checkout to the same cancellation checks as a workspace row.
        ILookup<Guid, RegisteredRepository> checkouts = CancellableRows.Read(checkoutRows, cancellationToken)
            .ToLookup(checkout => checkout.WorkspaceId,
                checkout => new RegisteredRepository(checkout.RepositoryId, checkout.CheckoutName, checkout.RepositoryName));
        return workspaces.Select(workspace => new RegisteredWorkspace(
            workspace.WorkspaceId, workspace.Code, workspace.Name, checkouts[workspace.WorkspaceId].ToArray())).ToArray();
    }

    /// <summary>
    /// Stages a new workspace after the writer has confirmed that its identity is free.
    /// </summary>
    internal void Add(WorkspaceRow workspace) => db.Workspaces.Add(workspace);

    /// <summary>
    /// Stages one checkout and its repository in the current write.
    /// </summary>
    internal void AddCheckout(WorkspaceRepositoryRow checkout) => db.WorkspaceRepositories.Add(checkout);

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
