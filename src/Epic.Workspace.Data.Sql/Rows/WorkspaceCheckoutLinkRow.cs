using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql.Rows;

/// <summary>
/// Holds the provider identity and filesystem seal that a later host needs to finish a link.
/// </summary>
internal sealed class WorkspaceCheckoutLinkRow
{
    /// <summary>
    /// The staging operation that sealed the checkout.
    /// </summary>
    public required Guid LinkId { get; init; }
    /// <summary>
    /// The workspace allowed to assign the checkout.
    /// </summary>
    public required Guid WorkspaceId { get; init; }
    /// <summary>
    /// The organization that owns the workspace.
    /// </summary>
    public required Guid OrganizationId { get; init; }
    /// <summary>
    /// The directory name used to find the checkout.
    /// </summary>
    public required string CheckoutName { get; init; }
    /// <summary>
    /// The portable key used to reserve the name.
    /// </summary>
    public required string CheckoutNameKey { get; init; }
    /// <summary>
    /// The layout where the clone was sealed.
    /// </summary>
    public required string Folder { get; init; }
    /// <summary>
    /// The selected catalog identity.
    /// </summary>
    public required Guid RepositoryId { get; init; }

    /// <summary>
    /// Whether the verified origin must still match an existing catalog entry.
    /// </summary>
    public required bool RelinksExisting { get; init; }
    /// <summary>
    /// The connection that verified the source.
    /// </summary>
    public required Guid ConnectionId { get; init; }
    /// <summary>
    /// The provider that owns the native identity.
    /// </summary>
    public required string Provider { get; init; }
    /// <summary>
    /// The organization reported by the provider.
    /// </summary>
    public required string ProviderOrganization { get; init; }
    /// <summary>
    /// The provider identity that survives a rename.
    /// </summary>
    public required string NativeRepositoryId { get; init; }
    /// <summary>
    /// The admitted clone address.
    /// </summary>
    public required string CloneUrl { get; init; }
    /// <summary>
    /// The locator used when the provider verified the repository.
    /// </summary>
    public required string Locator { get; init; }
    /// <summary>
    /// The label to use if this creates a catalog repository.
    /// </summary>
    public string? ShortKey { get; init; }
    /// <summary>
    /// The filesystem identity of the staged checkout.
    /// </summary>
    public required string CheckoutIdentity { get; init; }
    /// <summary>
    /// The filesystem identity of the staged Git metadata.
    /// </summary>
    public required string GitDirectoryIdentity { get; init; }

    /// <summary>The fresh Git configuration fingerprint retained for publication recovery.</summary>
    public string? GitConfiguration { get; init; }

    /// <summary>
    /// Rebuilds the verified source and seal as a single recovery decision.
    /// </summary>
    internal CheckoutLinkIntent Restore() => new(LinkId, WorkspaceId, CheckoutName, Folder, RepositoryId, RelinksExisting, ConnectionId,
        new(Provider, ProviderOrganization, NativeRepositoryId), new(CloneUrl), Locator, ShortKey,
        new(CheckoutIdentity, GitDirectoryIdentity, GitConfiguration));

    /// <summary>
    /// Retains the assignment and its seal under the same uniqueness rules as admission.
    /// </summary>
    internal static WorkspaceCheckoutLinkRow From(CheckoutLinkIntent link) => new()
    {
        LinkId = link.Id,
        WorkspaceId = link.WorkspaceId,
        OrganizationId = WorkspaceCatalogScope.OrganizationId,
        CheckoutName = link.CheckoutName,
        CheckoutNameKey = CheckoutOperation.NameKey(link.CheckoutName),
        Folder = link.Folder,
        RepositoryId = link.RepositoryId,
        RelinksExisting = link.RelinksExisting,
        ConnectionId = link.ConnectionId,
        Provider = link.Identity.Provider,
        ProviderOrganization = link.Identity.Organization,
        NativeRepositoryId = link.Identity.NativeRepositoryId,
        CloneUrl = link.CloneUrl.AbsoluteUri,
        Locator = link.Locator,
        ShortKey = link.ShortKey,
        CheckoutIdentity = link.Proof.Checkout,
        GitDirectoryIdentity = link.Proof.GitDirectory,
        GitConfiguration = link.Proof.GitConfiguration
    };
}
