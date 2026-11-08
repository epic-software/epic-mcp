using Epic.Domain.Reviews.PullRequest;

namespace Epic.Domain.Labs;

/// <summary>
/// Preserves a repository's identity across workspace and remote changes.
/// </summary>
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
    public GitRepository(Guid id, Guid organizationId, RepositoryOrigin origin = RepositoryOrigin.Unknown, string? shortName = null)
    {
        Id = LabsGuard.Identity(id, nameof(id));
        OrganizationId = LabsGuard.Identity(organizationId, nameof(organizationId));
        if (!Enum.IsDefined(origin))
            throw new ArgumentOutOfRangeException(nameof(origin));

        if (shortName is not null)
            ArgumentException.ThrowIfNullOrWhiteSpace(shortName);

        ShortName = shortName?.Trim();
        Origin = origin;
        Remotes = _remotes.AsReadOnly();
    }

    /// <summary>
    /// Links a clone source with no provider API connection.
    /// </summary>
    public RepositoryRemote LinkRemote(Uri cloneUrl) => AddRemote(new(Guid.NewGuid(), cloneUrl, null));

    /// <summary>
    /// Registers a branch under its exact name within this repository.
    /// </summary>
    public GitBranch AddBranch(string name, string tipSha, DateTimeOffset tipDate)
    {
        var branch = new GitBranch(Id, name, tipSha, tipDate);
        if (!_branches.TryAdd(branch.Name, branch))
            throw new InvalidOperationException("This branch is already registered.");

        return branch;
    }

    /// <summary>
    /// Links a clone source to the repository identity resolved by its provider.
    /// </summary>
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

    /// <summary>Matches pull request targets without interpreting the provider's locator.</summary>
    public RepositoryIdentity Identity { get; }
}
