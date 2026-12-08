using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Stores one checkout operation of a workspace, so that every host sharing the database sees which
/// checkout name a host works on and why a link or a clone failed.
/// </summary>
/// <remarks>The checkout name key is unique within the workspace, so a workspace retains one operation per name.</remarks>
internal sealed class WorkspaceCheckoutOperationRow
{
    /// <summary>
    /// The identity of the operation. The key.
    /// </summary>
    public required Guid OperationId { get; init; }

    /// <summary>
    /// The workspace whose checkout name the operation holds.
    /// </summary>
    public required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The organization that owns the workspace. The workspace is referenced together with it.
    /// </summary>
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The checkout name as the request gave it.
    /// </summary>
    public required string CheckoutName { get; init; }

    /// <summary>
    /// The checkout name in invariant uppercase. Unique within the workspace.
    /// </summary>
    public required string CheckoutNameKey { get; init; }

    /// <summary>
    /// What the operation does with the checkout, stored by its frozen name.
    /// </summary>
    public required CheckoutOperationKind Kind { get; init; }

    /// <summary>
    /// What a link or a clone clones, or null for a change.
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>The layout where this operation may have created staging files.</summary>
    public string? Folder { get; set; }

    /// <summary>The physical identity of the retained layout.</summary>
    public string? LayoutIdentity { get; set; }

    /// <summary>
    /// The host process that began the operation.
    /// </summary>
    public required Guid HostId { get; init; }

    /// <summary>
    /// When the host last renewed the operation, or when it failed.
    /// </summary>
    public required DateTimeOffset HeartbeatUtc { get; set; }

    /// <summary>
    /// The reason the operation failed, or null while it runs.
    /// </summary>
    public string? Failure { get; set; }
}
