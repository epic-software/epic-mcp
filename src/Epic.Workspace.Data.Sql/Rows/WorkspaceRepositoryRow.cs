namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores the checkout of one repository in one workspace: the reserved name and the local path.
/// </summary>
/// <remarks>The repository identity is the key, so a repository is checked out in at most one workspace.</remarks>
internal sealed class WorkspaceRepositoryRow
{
    /// <summary>
    /// The identity of the checked out repository. The key.
    /// </summary>
    public required Guid RepositoryId { get; init; }

    /// <summary>
    /// The workspace the checkout belongs to.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The organization that owns both the workspace and the repository.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The checkout name as the user entered it.
    /// </summary>
    public required string CheckoutName { get; init; }

    /// <summary>
    /// The checkout name in invariant uppercase. Unique within the workspace.
    /// </summary>
    public required string CheckoutNameKey { get; init; }

    /// <summary>
    /// The local folder of the checkout, or null when none is recorded.
    /// It is judged again before it leaves the adapter.
    /// </summary>
    public string? CheckoutPath { get; init; }

    /// <summary>
    /// The workspace. Null unless a query included it or the registering operation set it.
    /// </summary>
    public WorkspaceRow? Workspace { get; init; }

    /// <summary>
    /// The repository. Null unless a query included it or the registering operation set it.
    /// </summary>
    public RepositoryRow? Repository { get; init; }
}
