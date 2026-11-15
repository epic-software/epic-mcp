
namespace Epic.Workspace.Domain;

/// <summary>
/// Preserves a repository's identity across workspace and remote changes.
/// </summary>
/// <remarks>
/// Mutations require external synchronization. Remote and branch collections are live views.
/// Registration changes metadata only; this aggregate does not clone, fetch or contact a provider.
/// </remarks>
public sealed class GitRepository
{
    private readonly List<RepositoryRemote> _remotes = [];
    private readonly Dictionary<string, GitBranch> _branches = new(StringComparer.Ordinal);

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
    /// Exposes active and historical branches without permitting membership changes.
    /// </summary>
    public IReadOnlyCollection<GitBranch> Branches => _branches.Values;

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
    /// <exception cref="ArgumentException">An identity is empty or a supplied short name is blank.</exception>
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
            ArgumentException.ThrowIfNullOrWhiteSpace(shortName);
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
    /// <exception cref="ArgumentException">The URL does not meet the clone-only address policy.</exception>
    /// <exception cref="InvalidOperationException">An identical clone-only URL is already linked, compared ordinally.</exception>
    public RepositoryRemote LinkRemote(Uri cloneUrl) => AddRemote(new(Guid.NewGuid(), cloneUrl, null));

    /// <summary>
    /// Registers a branch under its exact name within this repository.
    /// </summary>
    /// <param name="name">A nonblank exact branch name. Names are compared ordinally.</param>
    /// <param name="tipSha">A full 40-character hexadecimal SHA-1.</param>
    /// <param name="tipDate">The commit instant, normalized to UTC.</param>
    /// <returns>The new active branch, already registered in this repository.</returns>
    /// <exception cref="ArgumentException">The name or tip hash is invalid.</exception>
    /// <exception cref="InvalidOperationException">The exact branch name is already registered.</exception>
    public GitBranch AddBranch(string name, string tipSha, DateTimeOffset tipDate)
    {
        var branch = new GitBranch(Id, name, tipSha, tipDate);
        if (!_branches.TryAdd(branch.Name, branch))
        {
            throw new InvalidOperationException("This branch is already registered.");
        }

        return branch;
    }

    /// <summary>
    /// Links a clone source to the repository identity resolved by its provider.
    /// </summary>
    /// <param name="cloneUrl">An absolute HTTPS clone URL without user information.</param>
    /// <param name="connection">A non-null provider connection in this repository's organization.</param>
    /// <param name="repositoryLocator">A nonblank provider-specific locator, retained verbatim.</param>
    /// <param name="identity">The non-null provider-resolved identity.</param>
    /// <returns>The linked remote with its provider routing target.</returns>
    /// <exception cref="ArgumentException">A required value or clone URL is invalid.</exception>
    /// <exception cref="InvalidOperationException">The organization differs, or this connection already has the identity or locator.</exception>
    /// <remarks>Provider resolution and identity canonicalization are caller responsibilities.</remarks>
    public RepositoryRemote LinkHostedRemote(Uri cloneUrl, ProviderConnection connection, string repositoryLocator, RepositoryIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryLocator);
        ArgumentNullException.ThrowIfNull(identity);
        if (connection.OrganizationId != OrganizationId)
        {
            throw new InvalidOperationException("The provider connection belongs to a different organization.");
        }

        return AddRemote(new(Guid.NewGuid(), cloneUrl, new(connection.Id, repositoryLocator, identity)));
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
            throw new ArgumentException("Use an absolute HTTPS URL without user information, or a file URL for a clone-only remote.", nameof(cloneUrl));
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
