using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Maps between a workspace registration and the rows that retain it.
/// </summary>
/// <remarks>The functions are pure and safe from any thread.</remarks>
internal static class RegistrationRowMapper
{
    /// <summary>
    /// Builds the rows of a new registration: the workspace, and a repository and a checkout per assignment.
    /// </summary>
    /// <param name="workspace">The admitted workspace with its repository assignments.</param>
    /// <param name="checkouts">The path and the optional short label of every assigned repository, by its identity.</param>
    /// <returns>The workspace row. Its checkouts carry their repository rows, so adding it stages all of them.</returns>
    /// <exception cref="KeyNotFoundException">An assigned repository has no entry in <paramref name="checkouts"/>.</exception>
    /// <remarks>A registered repository gets the Local origin: registration records folders, not remotes.</remarks>
    internal static WorkspaceRow ToRow(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts) => new()
    {
        WorkspaceId = workspace.Id,
        OrganizationId = workspace.OrganizationId,
        Code = workspace.Code,
        Name = workspace.Name,
        Checkouts = workspace.Repositories.Select(checkout => ToCheckoutRow(workspace, checkout, checkouts[checkout.RepositoryId])).ToList()
    };

    /// <summary>
    /// Maps a workspace row to the registered workspace with its repositories.
    /// </summary>
    /// <param name="row">The workspace row, loaded with its checkouts and their repositories.</param>
    /// <returns>The registered workspace. A repository without a short label gets its checkout name as the short key.</returns>
    /// <exception cref="InvalidOperationException">The repository of a checkout was not loaded.</exception>
    internal static RegisteredWorkspace ToRegistered(WorkspaceRow row) =>
        new(row.WorkspaceId, row.Code, row.Name, row.Checkouts.Select(ToRegistered).ToArray());

    private static RegisteredRepository ToRegistered(WorkspaceRepositoryRow checkout) =>
        new(checkout.RepositoryId, checkout.CheckoutName,
            LoadedNavigation.Require(checkout.Repository, nameof(checkout.Repository)).ShortName ?? checkout.CheckoutName);

    private static WorkspaceRepositoryRow ToCheckoutRow(WorkspaceAggregate workspace, WorkspaceRepository checkout, (string Path, string? ShortName) details) => new()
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
            Origin = StoredRepositoryOrigin.Write(RepositoryOrigin.Local),
            ShortName = details.ShortName
        }
    };
}
