
namespace Epic.Workspace.Domain;

/// <summary>
/// Preserves a repository's identity across workspace and remote changes.
/// </summary>
/// <remarks>
/// Mutations require external synchronization. The remote collection is a live view.
/// Registration changes metadata only; this aggregate does not clone, fetch or contact a provider.
/// </remarks>
public sealed class GitRepository
{
    private const string LocatorRule = "A hosted remote needs the provider's locator of its repository.";

    private readonly List<RepositoryRemote> _remotes = [];

    /// <summary>
    /// Keeps assignments and reviews tied to the same repository.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Scopes the workspaces and connections this repository can use.
    /// </summary>
    public Guid OrganizationId { get; }

    /// <summary>
    /// Gives the repository a compact label independent of its checkout.
    /// </summary>
    public string? ShortName { get; }

    /// <summary>
    /// Records where the repository came from, independently of its current remotes.
    /// </summary>
    public RepositoryOrigin Origin { get; }

    /// <summary>
    /// Exposes the current checkout reservation, if any.
    /// </summary>
    public WorkspaceRepository? Assignment { get; private set; }

    /// <summary>
    /// Exposes configured clone sources and hosted targets.
    /// </summary>
    public IReadOnlyList<RepositoryRemote> Remotes { get; }

    /// <summary>
    /// Selects the first configured source for cloning.
    /// </summary>
    public RepositoryRemote? PrimaryRemote => _remotes.Count == 0 ? null : _remotes[0];

    /// <summary>
    /// Registers a repository independently of a checkout.
    /// </summary>
    /// <param name="id">A nonempty stable repository identity.</param>
    /// <param name="organizationId">A nonempty organization identity.</param>
    /// <param name="origin">A defined provenance value.</param>
    /// <param name="shortName">A nonblank label, trimmed before retention, or null when absent.</param>
    /// <exception cref="WorkspaceRuleException">An identity is empty or a supplied short name is blank.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The origin is undefined.</exception>
    public GitRepository(Guid id, Guid organizationId, RepositoryOrigin origin = RepositoryOrigin.Unknown, string? shortName = null)
    {
        Id = WorkspaceGuard.Identity(id, nameof(id));
        OrganizationId = WorkspaceGuard.Identity(organizationId, nameof(organizationId));
        if (!Enum.IsDefined(origin))
        {
            throw new ArgumentOutOfRangeException(nameof(origin));
        }

        if (shortName is not null)
        {
            WorkspaceGuard.Text(shortName, "Supply a nonblank repository short name or leave it out.", nameof(shortName));
        }

        ShortName = shortName?.Trim();
        Origin = origin;
        Remotes = _remotes.AsReadOnly();
    }

    /// <summary>
    /// Links a clone source with no provider API connection.
    /// </summary>
    /// <param name="cloneUrl">An absolute HTTPS URL without user information, or an absolute file URL.</param>
    /// <returns>The linked remote. The first configured remote becomes <see cref="PrimaryRemote"/>.</returns>
    /// <exception cref="ArgumentNullException">The clone URL is null.</exception>
    /// <exception cref="WorkspaceRuleException">The URL does not meet the clone-only address policy.</exception>
    /// <exception cref="InvalidOperationException">An identical clone-only URL is already linked, compared ordinally.</exception>
    public RepositoryRemote LinkRemote(Uri cloneUrl) => AddRemote(new(Guid.NewGuid(), cloneUrl, null));

    /// <summary>
    /// Links a clone source to the repository identity resolved by its provider.
    /// </summary>
    /// <param name="cloneUrl">An absolute HTTPS clone URL without user information.</param>
    /// <param name="connection">A non-null provider connection in this repository's organization.</param>
    /// <param name="repositoryLocator">A nonblank provider-specific locator, retained verbatim.</param>
    /// <param name="identity">The non-null provider-resolved identity.</param>
    /// <returns>The linked remote with its provider routing target.</returns>
    /// <exception cref="ArgumentNullException">The clone URL, the connection or the identity is null.</exception>
    /// <exception cref="WorkspaceRuleException">The locator is blank or the clone URL is invalid.</exception>
    /// <exception cref="InvalidOperationException">The organization differs, or this connection already has the identity or locator.</exception>
    /// <remarks>Provider resolution and identity canonicalization are caller responsibilities.</remarks>
    public RepositoryRemote LinkHostedRemote(Uri cloneUrl, ProviderConnection connection, string repositoryLocator, RepositoryIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(connection);
        WorkspaceGuard.Text(repositoryLocator, LocatorRule, nameof(repositoryLocator));
        ArgumentNullException.ThrowIfNull(identity);
        if (connection.OrganizationId != OrganizationId)
        {
            throw new InvalidOperationException("The provider connection belongs to a different organization.");
        }

        return AddRemote(new(Guid.NewGuid(), cloneUrl, new(connection.Id, repositoryLocator, identity)));
    }

    /// <summary>
    /// Restores a retained remote in its retained position, after the remotes restored before it.
    /// </summary>
    /// <param name="cloneUrl">The retained clone address.</param>
    /// <param name="connectionId">The provider connection of a hosted remote, or null for a clone-only remote.</param>
    /// <param name="repositoryLocator">The retained locator of a hosted remote, or null for a clone-only remote.</param>
    /// <param name="identity">The retained provider identity of a hosted remote, or null for a clone-only remote.</param>
    /// <returns>The restored remote.</returns>
    /// <remarks>
    /// A retained remote was judged when it was linked and is not judged against the others again. Use this
    /// only to rebuild the repository from storage before an edit.
    /// </remarks>
    /// <exception cref="WorkspaceRuleException">
    /// The clone address is invalid, or the connection, the locator and the identity are not given together.
    /// </exception>
    public RepositoryRemote RestoreRemote(Uri cloneUrl, Guid? connectionId = null, string? repositoryLocator = null,
        RepositoryIdentity? identity = null)
    {
        if (connectionId is null != repositoryLocator is null || connectionId is null != identity is null)
        {
            throw new WorkspaceRuleException("A hosted remote needs its connection, its locator and its identity together.", nameof(connectionId));
        }

        var remote = new RepositoryRemote(Guid.NewGuid(), cloneUrl,
            connectionId is { } connection ? new(connection, repositoryLocator!, identity!) : null);
        _remotes.Add(remote);
        return remote;
    }

    /// <summary>
    /// Pins the hosted repository that a provider verified as the origin of this repository's checkout, or
    /// refreshes the pin it already has.
    /// </summary>
    /// <param name="cloneUrl">The verified clone address.</param>
    /// <param name="connection">The provider connection the origin was verified through.</param>
    /// <param name="repositoryLocator">The provider's current locator of the repository.</param>
    /// <param name="identity">The provider's identity of the repository.</param>
    /// <returns>
    /// True when the repository now carries the pin. False when the connection does not serve the provider
    /// of the identity, or when the repository is already pinned through another connection or to another
    /// native repository. Nothing changes on false.
    /// </returns>
    /// <remarks>
    /// A repository without a hosted remote gets one after its other remotes. A repository whose hosted
    /// remotes all carry this connection, this provider and this native repository ID keeps their positions
    /// and takes the new address, locator and organization, which is how a rename or a transfer is followed.
    /// A pin is deliberately stricter than <see cref="LinkHostedRemote"/>, which also admits a mirror on
    /// another connection: a checkout has one origin.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The clone address, the connection or the identity is null.</exception>
    /// <exception cref="WorkspaceRuleException">The locator is blank or the clone address is invalid.</exception>
    /// <exception cref="InvalidOperationException">The connection belongs to another organization.</exception>
    public bool TryPinHostedRemote(Uri cloneUrl, ProviderConnection connection, string repositoryLocator, RepositoryIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(connection);
        WorkspaceGuard.Text(repositoryLocator, LocatorRule, nameof(repositoryLocator));
        ArgumentNullException.ThrowIfNull(identity);
        if (connection.OrganizationId != OrganizationId)
        {
            throw new InvalidOperationException("The provider connection belongs to a different organization.");
        }

        if (!connection.Serves(identity))
        {
            return false;
        }

        if (!_remotes.Exists(remote => remote.HostedTarget is not null))
        {
            LinkHostedRemote(cloneUrl, connection, repositoryLocator, identity);
            return true;
        }

        if (_remotes.Exists(remote => remote.HostedTarget is { } pinned && (pinned.ConnectionId != connection.Id
            || !pinned.Identity.HasSameNativeId(identity))))
        {
            return false;
        }

        for (int index = 0; index < _remotes.Count; index++)
        {
            if (_remotes[index].HostedTarget is not null)
            {
                _remotes[index] = new RepositoryRemote(_remotes[index].Id, cloneUrl, new(connection.Id, repositoryLocator, identity));
            }
        }

        return true;
    }

    /// <summary>
    /// Keeps both sides of the in-memory reservation tied to the same assignment.
    /// </summary>
    internal void SetAssignment(WorkspaceRepository? assignment) => Assignment = assignment;

    private RepositoryRemote AddRemote(RepositoryRemote remote)
    {
        if (_remotes.Any(existing => remote.HostedTarget is { } target
            ? existing.HostedTarget is { } hosted && hosted.ConnectionId == target.ConnectionId
                && (hosted.Identity == target.Identity || hosted.RepositoryLocator == target.RepositoryLocator)
            : existing.HostedTarget is null && string.Equals(existing.CloneUrl.AbsoluteUri, remote.CloneUrl.AbsoluteUri, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException("This remote is already linked.");
        }

        _remotes.Add(remote);
        return remote;
    }
}

/// <summary>
/// Separates the address Git clones from the target a provider API acts on.
/// </summary>
public sealed class RepositoryRemote
{
    /// <summary>
    /// Validates a clone address before it joins a repository's remote inventory.
    /// </summary>
    /// <remarks>A file URL is allowed only without a hosted target. The repository supplies the identity and validates duplicate routing.</remarks>
    internal RepositoryRemote(Guid id, Uri cloneUrl, HostedRepositoryTarget? hostedTarget)
    {
        ArgumentNullException.ThrowIfNull(cloneUrl);
        if (!cloneUrl.IsAbsoluteUri
            || !(cloneUrl.Scheme == Uri.UriSchemeHttps && cloneUrl.Host.Length > 0 && cloneUrl.UserInfo.Length == 0
                || hostedTarget is null && cloneUrl.IsFile))
        {
            throw new WorkspaceRuleException("Use an absolute HTTPS URL without user information, or a file URL for a clone-only remote.", nameof(cloneUrl));
        }

        Id = id;
        CloneUrl = cloneUrl;
        HostedTarget = hostedTarget;
    }

    /// <summary>
    /// Lets callers select a remote explicitly.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Supplies the address for Git clone operations.
    /// </summary>
    public Uri CloneUrl { get; }

    /// <summary>
    /// Supplies API routing when this remote is linked to a provider connection.
    /// </summary>
    public HostedRepositoryTarget? HostedTarget { get; }
}

/// <summary>
/// Gives an adapter a repository locator in the scope of one connection.
/// </summary>
public sealed record HostedRepositoryTarget
{
    /// <summary>
    /// Retains the connection, opaque locator and resolved identity already admitted by the repository.
    /// </summary>
    internal HostedRepositoryTarget(Guid connectionId, string repositoryLocator, RepositoryIdentity identity)
    {
        ConnectionId = connectionId;
        RepositoryLocator = repositoryLocator;
        Identity = identity;
    }

    /// <summary>
    /// Selects the configured connection for provider operations.
    /// </summary>
    public Guid ConnectionId { get; }

    /// <summary>
    /// Preserves the adapter's locator without interpreting its format.
    /// </summary>
    public string RepositoryLocator { get; }

    /// <summary>
    /// Matches pull request targets without interpreting the provider's locator.
    /// </summary>
    public RepositoryIdentity Identity { get; }
}
