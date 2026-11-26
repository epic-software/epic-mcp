using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;

namespace Epic.Workspace.Data.Sql.RowMappers;

/// <summary>
/// Maps loaded rows to the catalog facts that other modules read.
/// </summary>
/// <remarks>The functions are pure and safe from any thread.</remarks>
internal static class CatalogRowMapper
{
    /// <summary>
    /// Maps a workspace row to its catalog summary.
    /// </summary>
    /// <param name="row">The workspace row.</param>
    /// <returns>The summary.</returns>
    internal static WorkspaceSummary ToSummary(WorkspaceRow row) => new(row.WorkspaceId, row.OrganizationId, row.Code, row.Name);

    /// <summary>Maps the retained fields of one hosted remote.</summary>
    internal static HostedRepository ToHosted(Guid? connectionId, string? repositoryLocator, string? providerIdentity) =>
        connectionId is { } connection && repositoryLocator is { } locator
            ? new(connection, locator, StoredProviderIdentity.Read(providerIdentity))
            : throw new InvalidDataException("A stored repository remote names a provider endpoint without a locator.");
}
