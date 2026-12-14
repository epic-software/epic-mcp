using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Builds the rows that retain a workspace registration.
/// </summary>
/// <remarks>The functions are pure and safe from any thread.</remarks>
internal static class RegistrationRowMapper
{
    /// <summary>
    /// Builds the workspace row of a new registration.
    /// </summary>
    /// <param name="workspace">The admitted workspace with its repository assignments.</param>
    /// <returns>The workspace row before its checkouts are staged.</returns>
    internal static WorkspaceRow ToRow(WorkspaceAggregate workspace) => new()
    {
        WorkspaceId = workspace.Id,
        OrganizationId = workspace.OrganizationId,
        Code = workspace.Code,
        Name = workspace.Name,
        Folder = workspace.Folder
    };

    /// <summary>Builds one local checkout and its repository without recording remotes.</summary>
    internal static WorkspaceRepositoryRow ToCheckoutRow(WorkspaceAggregate workspace, WorkspaceRepository checkout, (string Path, string? ShortName) details) => new()
    {
        RepositoryId = checkout.RepositoryId,
        WorkspaceId = workspace.Id,
        OrganizationId = workspace.OrganizationId,
        CheckoutName = checkout.CheckoutName,
        CheckoutNameKey = checkout.CheckoutNameKey,
        CheckoutPath = details.Path,
        Repository = new RepositoryRow
        {
            RepositoryId = checkout.RepositoryId,
            OrganizationId = workspace.OrganizationId,
            OwnerWorkspaceId = workspace.Id,
            Origin = RepositoryOrigin.Local,
            ShortName = details.ShortName
        }
    };
}
