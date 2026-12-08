namespace Epic.Workspace;

/// <summary>
/// Retains the moves of one checkout deletion until the data is restored or removed.
/// </summary>
/// <param name="Id">The deletion identity.</param>
/// <param name="WorkspaceId">The workspace that held the checkout.</param>
/// <param name="CheckoutName">The reserved checkout name.</param>
/// <param name="Folder">The workspace folder that contains these moves.</param>
/// <param name="Moves">The planned moves, in execution order.</param>
/// <param name="Released">Whether the assignment release committed.</param>
public sealed record CheckoutDeletionIntent(Guid Id, Guid WorkspaceId, string CheckoutName, string Folder,
    CheckoutDirectoryMove[] Moves, bool Released = false);

/// <summary>
/// Identifies the directory to reconcile, even if a different directory takes its original name.
/// </summary>
/// <param name="Original">The path before quarantine.</param>
/// <param name="Aside">The sibling path used during quarantine.</param>
/// <param name="Identity">The filesystem's identity of the directory being moved.</param>
public sealed record CheckoutDirectoryMove(string Original, string Aside, string Identity);
