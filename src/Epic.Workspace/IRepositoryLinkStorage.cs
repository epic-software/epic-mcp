using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Retains managed checkout assignments and their repository identities across release and relink.
/// </summary>
/// <remarks>
/// Each operation honors the host's workspace limit. Writes check the relevant state again in the
/// same transaction as the change and can throw <see cref="WorkspaceStorageException"/>.
/// </remarks>
public interface IRepositoryLinkStorage
{
    /// <summary>
    /// Reads the workspace folder and checkout assignments in one snapshot, or null when the workspace is unavailable.
    /// </summary>
    RepositoryLinkSnapshot? Read(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the current reservation and remote before a clone without exposing another assignment or reserving the name.
    /// </summary>
    RepositoryLinkStatus CheckLink(Guid workspaceId, WorkspaceLayout expectedLayout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken);

    /// <summary>
    /// Assigns the clone's retained identity or stores a new repository after confirming the folder and name are still available.
    /// </summary>
    /// <param name="workspaceId">The workspace whose managed folder contains the clone.</param>
    /// <param name="expectedLayout">The layout in which the caller found the checkout.</param>
    /// <param name="checkoutName">The portable folder segment of the checkout.</param>
    /// <param name="candidate">An unassigned repository whose primary remote, if any, was admitted by the aggregate.</param>
    /// <param name="cancellationToken">Cancels the storage operation before commit.</param>
    RepositoryLinkResult TryLink(Guid workspaceId, WorkspaceLayout expectedLayout, string checkoutName, GitRepository candidate,
        CancellationToken cancellationToken);

    /// <summary>
    /// Clears the retained external path only while the layout and that assignment still match the caller's observation.
    /// </summary>
    bool TryAdopt(Guid workspaceId, WorkspaceLayout expectedLayout, ManagedRepositoryCheckout checkout, CancellationToken cancellationToken);

    /// <summary>
    /// Releases the observed checkout assignment while preserving its repository and every remote.
    /// </summary>
    bool TryRelease(Guid workspaceId, string? expectedFolder, ManagedRepositoryCheckout checkout, CancellationToken cancellationToken);
}

/// <summary>
/// Holds the retained folder and assignments of one workspace before any filesystem reads.
/// </summary>
public sealed record RepositoryLinkSnapshot(string? Folder, ManagedRepositoryCheckout[] Checkouts)
{
    /// <summary>The folder exactly as retained, or null if none is set.</summary>
    public string? Folder { get; } = Folder;

    /// <summary>The assigned repositories ordered by checkout name and identity.</summary>
    public ManagedRepositoryCheckout[] Checkouts { get; } = Checkouts;
}

/// <summary>
/// Identifies one checkout assignment, with the retained and published path distinguished for disk operations.
/// </summary>
public sealed record ManagedRepositoryCheckout(Guid RepositoryId, string Name, string CheckoutName, string? ShortName,
    string? StoredPath, string? CheckoutPath, Uri? CloneUrl, HostedRepository[] HostedRepositories)
{
    /// <summary>The repository's durable identity.</summary>
    public Guid RepositoryId { get; } = RepositoryId;

    /// <summary>The display name published by the workspace catalog.</summary>
    public string Name { get; } = Name;

    /// <summary>The directory segment reserved within the workspace.</summary>
    public string CheckoutName { get; } = CheckoutName;

    /// <summary>The optional short label of the repository.</summary>
    public string? ShortName { get; } = ShortName;

    /// <summary>The retained checkout path, or null when the assignment is managed by the workspace.</summary>
    public string? StoredPath { get; } = StoredPath;

    /// <summary>The validated checkout path, or null when no local path can be published.</summary>
    public string? CheckoutPath { get; } = CheckoutPath;

    /// <summary>The retained hosted clone address eligible for a replacement checkout, if present.</summary>
    public Uri? CloneUrl { get; } = CloneUrl;

    /// <summary>The admitted HTTPS address of the primary remote, including clone-only origins.</summary>
    public Uri? KnownCloneUrl { get; init; }

    /// <summary>The known hosted remotes, in retained order.</summary>
    public HostedRepository[] HostedRepositories { get; } = HostedRepositories;
}

/// <summary>
/// Describes the link decision committed under the storage writer lock.
/// </summary>
public sealed record RepositoryLinkResult(RepositoryLinkStatus Status, Guid? RepositoryId = null)
{
    /// <summary>The observed result of checking or assigning the checkout.</summary>
    public RepositoryLinkStatus Status { get; } = Status;

    /// <summary>The visible repository identity for a newly linked or already tracked checkout, if any.</summary>
    public Guid? RepositoryId { get; } = RepositoryId;
}

/// <summary>
/// Explains whether the discovered checkout could be assigned without replacing another checkout.
/// </summary>
public enum RepositoryLinkStatus
{
    /// <summary>The checkout can proceed based on the observed snapshot.</summary>
    Ready,

    /// <summary>The checkout was assigned.</summary>
    Linked,

    /// <summary>The same managed checkout is already assigned here.</summary>
    AlreadyLinked,

    /// <summary>A different checkout has the name.</summary>
    NameTaken,

    /// <summary>The repository identity is unavailable for this assignment.</summary>
    RepositoryAssigned,

    /// <summary>The workspace or its layout no longer grants this operation.</summary>
    Changed
}
