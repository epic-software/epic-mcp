using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Resolves assigned checkouts without letting a derived managed path bypass the workspace's filesystem checks.
/// </summary>
public sealed class WorkspaceCheckoutAccess(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files)
    : IWorkspaceCheckoutLookup, IWorkspaceWorktreeEligibility
{
    /// <inheritdoc />
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId) =>
        store.Read(reader => Read(reader, workspaceId, repositoryId, organizationId).Path, CancellationToken.None);

    /// <inheritdoc />
    public ReviewWorktreeCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        store.Read<ReviewWorktreeCheckout>(reader =>
        {
            (ReviewWorktreeEligibility Eligibility, string? Path) checkout = Read(reader, workspaceId, repositoryId, null);
            return new(checkout.Eligibility, checkout.Eligibility == ReviewWorktreeEligibility.Ready ? checkout.Path : null);
        }, cancellationToken);

    private (ReviewWorktreeEligibility Eligibility, string? Path) Read(IWorkspaceCheckoutReader reader,
        Guid workspaceId, Guid repositoryId, Guid? organizationId)
    {
        if (reader.Find(workspaceId) is not { } current || organizationId is { } scope && current.Workspace.OrganizationId != scope
            || current.Find(repositoryId)?.Assignment is not { } assignment)
        {
            return (ReviewWorktreeEligibility.Unavailable, null);
        }

        string? path = current.Workspace.CheckoutPath(repositoryId);
        if (!assignment.Placement.IsManaged)
        {
            return (ReviewWorktreeEligibility.RequiresManagedCheckout, path);
        }

        return current.Workspace.Layout is { } layout && path is not null && files.IsManagedCheckout(layout, path)
            ? (ReviewWorktreeEligibility.Ready, path)
            : (ReviewWorktreeEligibility.MissingCheckout, null);
    }
}
