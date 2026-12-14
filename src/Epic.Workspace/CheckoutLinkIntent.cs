using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Retains a provider-verified assignment across the filesystem rename and catalog commit.
/// </summary>
/// <param name="Id">The staging operation that sealed the clone.</param>
/// <param name="WorkspaceId">The workspace that may finish the assignment.</param>
/// <param name="CheckoutName">The name reserved for the checkout.</param>
/// <param name="Folder">The layout in which the clone was sealed.</param>
/// <param name="RepositoryId">The catalog identity selected before publication.</param>
/// <param name="RelinksExisting">Whether the verified source must still match a retained repository.</param>
/// <param name="ConnectionId">The provider connection that verified the source.</param>
/// <param name="Identity">The source's stable provider identity.</param>
/// <param name="CloneUrl">The admitted clone address.</param>
/// <param name="Locator">The provider locator at the time of verification.</param>
/// <param name="ShortKey">The label to use for a new repository.</param>
/// <param name="Proof">The checkout and Git directory identities captured while staging.</param>
public sealed record CheckoutLinkIntent(Guid Id, Guid WorkspaceId, string CheckoutName, string Folder, Guid RepositoryId, bool RelinksExisting,
    Guid ConnectionId, RepositoryIdentity Identity, Uri CloneUrl, string Locator, string? ShortKey, CheckoutCloneProof Proof);

/// <summary>
/// Identifies the two directories that must survive publication together with the staging seal.
/// </summary>
/// <param name="Checkout">The staged checkout directory identity.</param>
/// <param name="GitDirectory">The staged Git metadata directory identity.</param>
/// <param name="GitConfiguration">Fingerprint of the fresh local configuration that retains the admitted origin.</param>
public sealed record CheckoutCloneProof(string Checkout, string GitDirectory, string? GitConfiguration = null);

/// <summary>
/// Describes the destination of a durable link intent.
/// </summary>
public enum CheckoutLinkDestination
{
    /// <summary>
    /// The destination is vacant.
    /// </summary>
    Missing,

    /// <summary>
    /// Both directories and the seal belong to the staged clone.
    /// </summary>
    Verified,

    /// <summary>
    /// Automatic completion would attach history without sufficient evidence.
    /// </summary>
    Conflict
}
