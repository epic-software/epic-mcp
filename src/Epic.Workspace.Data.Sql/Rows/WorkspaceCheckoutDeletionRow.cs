namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Retains one checkout quarantine until cleanup or restoration finishes.
/// </summary>
internal sealed class WorkspaceCheckoutDeletionRow
{
    /// <summary>
    /// The deletion identity.
    /// </summary>
    internal required Guid DeletionId { get; init; }

    /// <summary>
    /// The workspace that held the checkout.
    /// </summary>
    internal required Guid WorkspaceId { get; init; }

    /// <summary>
    /// The organization used by the workspace foreign key.
    /// </summary>
    internal required Guid OrganizationId { get; init; }

    /// <summary>
    /// The checkout name used to acquire its mutation gate.
    /// </summary>
    internal required string CheckoutName { get; init; }

    /// <summary>
    /// The folder the checkout was moved within.
    /// </summary>
    internal required string Folder { get; init; }

    /// <summary>
    /// The recorded paths and directory identities.
    /// </summary>
    internal required string Moves { get; init; }

    /// <summary>
    /// Whether the catalog released the assignment.
    /// </summary>
    internal bool Released { get; set; }
}
