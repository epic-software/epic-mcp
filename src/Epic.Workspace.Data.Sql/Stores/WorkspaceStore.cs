using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;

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
    /// Finds one workspace of one organization.
    /// </summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <param name="organizationId">The organization that must own the workspace.</param>
    /// <returns>The row, or null when the organization has no workspace with this identity.</returns>
    internal WorkspaceRow? FindInOrganization(Guid workspaceId, Guid organizationId) =>
        db.Workspaces.SingleOrDefault(row => row.WorkspaceId == workspaceId && row.OrganizationId == organizationId);

    /// <summary>
    /// Reads the folders of every workspace but one, in every organization, because all of them share the host's disk.
    /// </summary>
    /// <param name="workspaceId">The workspace to leave out.</param>
    /// <param name="cancellationToken">Cancels enumeration of the folders.</param>
    /// <returns>The folders as stored, in workspace identity order. They are not judged here.</returns>
    internal string[] OtherFolders(Guid workspaceId, CancellationToken cancellationToken) =>
        CancellableRows.Read(db.Workspaces.Where(row => row.WorkspaceId != workspaceId && row.Folder != null)
            .OrderBy(row => row.WorkspaceId).Select(row => row.Folder!), cancellationToken).ToArray();

    /// <summary>
    /// Tells whether a checkout of the workspace has no path of its own, so its path derives from the workspace folder.
    /// </summary>
    /// <param name="workspaceId">The workspace identity.</param>
    /// <returns>True when at least one checkout of the workspace stores no path.</returns>
    internal bool HasManagedCheckout(Guid workspaceId) =>
        db.WorkspaceRepositories.Any(row => row.WorkspaceId == workspaceId && row.CheckoutPath == null);

    /// <summary>
    /// Supplies Workspace's folder rule with the claims and checkout activity retained under the writer lock.
    /// </summary>
    internal WorkspaceFolderSaveOutcome AdmitFolder(Guid workspaceId, WorkspaceRow? current, WorkspaceLayout? requested,
        IWorkspaceFolderFiles? files, TimeProvider clock, CancellationToken cancellationToken)
    {
        DateTimeOffset cutoff = clock.GetUtcNow() - CheckoutOperation.Lease;
        bool hasCheckoutWork = current is not null && (db.WorkspaceCheckoutLinks.Any(link => link.WorkspaceId == workspaceId)
            || db.WorkspaceCheckoutDeletions.Any(deletion => deletion.WorkspaceId == workspaceId)
            || db.WorkspaceCheckoutOperations.Any(operation => operation.WorkspaceId == workspaceId && operation.Failure == null
                && operation.HeartbeatUtc >= cutoff));
        return WorkspaceFolderPolicy.Evaluate(current?.Folder, requested, current is not null && HasManagedCheckout(workspaceId),
            hasCheckoutWork, layout => files?.TryEnsureLayout(layout, OtherFolders(workspaceId, cancellationToken), cancellationToken) == true);
    }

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
    /// Batches the tool's checkouts without publishing local paths or opening a new transaction per workspace.
    /// </summary>
    internal WorkspaceCatalogEntry[] Catalog(Guid organizationId, Guid[]? permitted, CancellationToken token)
    {
        IQueryable<WorkspaceRow> visible = Visible(organizationId, permitted);
        WorkspaceSummary[] workspaces = [.. CancellableRows.Read(InNameOrder(visible)
            .Select(row => new WorkspaceSummary(row.WorkspaceId, row.OrganizationId, row.Code, row.Name)), token)];
        var query = db.WorkspaceRepositories
            .Where(row => row.OrganizationId == organizationId && visible.Any(w => w.WorkspaceId == row.WorkspaceId))
            .OrderBy(row => row.CheckoutName).ThenBy(row => row.RepositoryId)
            .Select(row => new { row.WorkspaceId, row.RepositoryId, row.CheckoutName, row.Repository!.ShortName });
        ILookup<Guid, CatalogCheckout> checkouts = CancellableRows.Read(query, token)
            .ToLookup(row => row.WorkspaceId, row => new CatalogCheckout(row.RepositoryId, row.CheckoutName, row.ShortName));
        return [.. workspaces.Select(w => new WorkspaceCatalogEntry(w, [.. checkouts[w.Id]]))];
    }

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
