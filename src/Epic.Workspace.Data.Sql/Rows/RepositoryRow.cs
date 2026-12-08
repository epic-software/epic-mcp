using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores the local identity of one repository, which review artifacts and checkouts refer to.
/// </summary>
internal sealed class RepositoryRow
{
    /// <summary>
    /// The repository identity. The key.
    /// </summary>
    public required Guid RepositoryId { get; init; }

    /// <summary>
    /// The organization that owns the repository. Checkouts and remotes reference it together with the identity.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// Retains the workspace that owns the repository even when its checkout is released.
    /// </summary>
    public required Guid OwnerWorkspaceId { get; init; }

    /// <summary>
    /// Where the repository came from. Stored under frozen names.
    /// </summary>
    public required RepositoryOrigin Origin { get; init; }

    /// <summary>
    /// The short label of the repository, or null when it has none.
    /// </summary>
    public string? ShortName { get; init; }

    /// <summary>
    /// The remotes known for the repository. Empty unless a query included them.
    /// </summary>
    public List<RepositoryRemoteRow> Remotes { get; init; } = [];
}
