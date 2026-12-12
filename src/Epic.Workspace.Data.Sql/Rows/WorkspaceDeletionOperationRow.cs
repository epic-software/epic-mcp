namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Keeps filesystem recovery reachable after its workspace row is removed.
/// </summary>
internal sealed class WorkspaceDeletionOperationRow
{
    /// <summary>
    /// Excludes other writes to this workspace until recovery finishes.
    /// </summary>
    public Guid WorkspaceId { get; init; }

    /// <summary>
    /// Scopes recovery after the catalog entry is gone.
    /// </summary>
    public Guid OrganizationId { get; init; }

    /// <summary>
    /// Identifies the confirmed operation that is allowed to resume.
    /// </summary>
    public Guid OperationId { get; init; }

    /// <summary>
    /// Reserves the original layout until the staged paths settle.
    /// </summary>
    public string? Folder { get; init; }

    /// <summary>
    /// Detects a replacement directory before recovery continues.
    /// </summary>
    public string? LayoutIdentity { get; init; }

    /// <summary>
    /// Stores the verified path and directory identities before their corresponding moves.
    /// </summary>
    public required string Moves { get; init; }

    /// <summary>
    /// Carries the filesystem capability requirement across retries.
    /// </summary>
    public bool RequiresCheckout { get; init; }

    /// <summary>
    /// Decides whether to restore or remove staged data.
    /// </summary>
    public int Phase { get; init; }

    /// <summary>
    /// Limits retention of a settled outcome after the manifest has been cleared.
    /// </summary>
    public long? SettledUtcTicks { get; init; }
}
