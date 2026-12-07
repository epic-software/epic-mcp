namespace Epic.Workspace.Domain;

/// <summary>
/// Controls which repositories share a workspace checkout directory.
/// </summary>
/// <remarks>
/// Assignment updates both this aggregate and the supplied repository instance. Synchronize mutations
/// externally and persist both sides together. Repositories exposes live membership, not a snapshot.
/// No method creates, moves or deletes filesystem directories.
/// </remarks>
public sealed class Workspace
{
    private readonly Dictionary<Guid, WorkspaceRepository> _repositories = new();

    /// <summary>
    /// Identifies the workspace independently of its display name.
    /// </summary>
    public Guid Id { get; }

    /// <summary>
    /// Scopes repository assignment and workspace code uniqueness.
    /// </summary>
    public Guid OrganizationId { get; }

    /// <summary>
    /// Keeps workspace URLs stable when the display name changes.
    /// </summary>
    public string Code { get; }

    /// <summary>
    /// Gives users a readable label for the workspace.
    /// </summary>
    public string Name { get; private set; }

    /// <summary>
    /// Names the folder that holds the repositories and worktrees Epic manages, or is null while none is chosen.
    /// </summary>
    public string? Folder => Layout?.Folder;

    /// <summary>
    /// Composes the managed paths below the folder, or is null while none is chosen.
    /// </summary>
    public WorkspaceLayout? Layout { get; private set; }

    /// <summary>
    /// Exposes the checkout layout without allowing callers to change membership.
    /// </summary>
    public IReadOnlyCollection<WorkspaceRepository> Repositories => _repositories.Values;

    /// <summary>
    /// Creates a workspace with a stable organization and URL code.
    /// </summary>
    /// <param name="id">A nonempty workspace identity.</param>
    /// <param name="organizationId">A nonempty owning organization identity.</param>
    /// <param name="code">One to 20 lowercase ASCII letters, digits or hyphens, retained verbatim.</param>
    /// <param name="name">A nonblank single-line name, trimmed and limited to 200 UTF-16 characters.</param>
    /// <exception cref="ArgumentException">An identity, code or display name is invalid.</exception>
    public Workspace(Guid id, Guid organizationId, string code, string name)
    {
        Id = WorkspaceGuard.Identity(id, nameof(id));
        OrganizationId = WorkspaceGuard.Identity(organizationId, nameof(organizationId));
        if (code is null || code.Length is < 1 or > 20
            || !code.All(static c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
        {
            throw new ArgumentException("Use 1 through 20 lowercase ASCII letters, digits or hyphens.", nameof(code));
        }

        Code = code;
        Name = ValidateName(name);
    }

    /// <summary>
    /// Changes the display name while preserving identity and URLs.
    /// </summary>
    /// <param name="name">A nonblank single-line name, trimmed and limited to 200 UTF-16 characters.</param>
    /// <exception cref="ArgumentException">The name is null, blank, too long or contains a control or line-separator character.</exception>
    public void Rename(string name) => Name = ValidateName(name);

    /// <summary>
    /// Chooses or replaces the folder that holds this workspace's managed repositories and worktrees.
    /// </summary>
    /// <param name="folder">A fully qualified local folder below a filesystem root, of at most 150 characters after normalization.</param>
    /// <exception cref="ArgumentException">The text is not a workspace folder by <see cref="WorkspaceLayout.TryCreate"/>. The folder that was chosen before stays.</exception>
    /// <remarks>
    /// Replacing the folder moves nothing. A managed checkout is derived from the folder and its
    /// checkout name, so it resolves below the new folder from then on. Whether another workspace
    /// uses an overlapping folder is decided by the use case, which knows the other workspaces.
    /// </remarks>
    public void ChooseFolder(string folder) => Layout = WorkspaceLayout.Create(folder);

    /// <summary>
    /// Returns the workspace to having no folder.
    /// </summary>
    /// <remarks>
    /// The use case refuses this while a managed checkout exists. The aggregate cannot, because it
    /// does not know which checkouts carry a path of their own.
    /// </remarks>
    public void ClearFolder() => Layout = null;

    /// <summary>
    /// Creates an Epic repository registration in this workspace.
    /// </summary>
    /// <param name="checkoutName">A portable directory segment admitted by <see cref="AssignRepository"/>.</param>
    /// <param name="origin">A defined repository provenance value.</param>
    /// <param name="shortName">A nonblank short label, or null when absent.</param>
    /// <returns>A new repository already assigned to this workspace, with no remotes or branches.</returns>
    /// <exception cref="ArgumentException">The checkout name or short label is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The origin is undefined.</exception>
    /// <exception cref="InvalidOperationException">The checkout name is already reserved.</exception>
    public GitRepository CreateRepository(string checkoutName, RepositoryOrigin origin = RepositoryOrigin.Local, string? shortName = null)
    {
        var repository = new GitRepository(Guid.NewGuid(), OrganizationId, origin, shortName);
        AssignRepository(repository, checkoutName);
        return repository;
    }

    /// <summary>
    /// Reserves a checkout name for an unassigned repository in the same organization.
    /// </summary>
    /// <param name="repository">The non-null unassigned repository instance to update with this reservation.</param>
    /// <param name="checkoutName">One to 100 UTF-16 characters forming a portable directory segment, without leading or trailing spaces, a trailing period, device names or forbidden filename characters.</param>
    /// <exception cref="ArgumentNullException">The repository is null.</exception>
    /// <exception cref="ArgumentException">The checkout name is invalid.</exception>
    /// <exception cref="InvalidOperationException">Organizations differ, the repository is assigned, or the name is reserved after invariant uppercasing.</exception>
    public void AssignRepository(GitRepository repository, string checkoutName)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repository.OrganizationId != OrganizationId)
        {
            throw new InvalidOperationException("The repository belongs to a different organization.");
        }

        if (repository.Assignment is not null || _repositories.ContainsKey(repository.Id))
        {
            throw new InvalidOperationException("The repository already belongs to a workspace.");
        }

        WorkspaceGuard.CheckoutName(checkoutName);
        var checkoutNameKey = checkoutName.ToUpperInvariant();
        if (_repositories.Values.Any(item => item.CheckoutNameKey == checkoutNameKey))
        {
            throw new InvalidOperationException("The checkout name is already in use in this workspace.");
        }

        var assignment = new WorkspaceRepository(Id, repository.Id, checkoutName);
        _repositories.Add(repository.Id, assignment);
        repository.SetAssignment(assignment);
    }

    /// <summary>
    /// Releases the checkout name while preserving repository identity and remote links.
    /// </summary>
    /// <param name="repository">The repository instance holding this workspace's exact reservation object.</param>
    /// <returns>True when both sides are cleared; false when this instance does not hold the workspace's reservation.</returns>
    /// <exception cref="ArgumentNullException">The repository is null.</exception>
    public bool UnassignRepository(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repository.Assignment is not { } assignment
            || !_repositories.TryGetValue(repository.Id, out WorkspaceRepository? current)
            || !ReferenceEquals(current, assignment))
        {
            return false;
        }

        _repositories.Remove(repository.Id);
        repository.SetAssignment(null);
        return true;
    }

    private static string ValidateName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        if (trimmed.Length > 200 || name.Any(static c => char.IsControl(c) || c is '\u2028' or '\u2029'))
        {
            throw new ArgumentException("Use 1 through 200 characters on one line.", nameof(name));
        }

        return trimmed;
    }
}

/// <summary>
/// Holds the checkout name a workspace reserves for a repository.
/// </summary>
public sealed class WorkspaceRepository
{
    /// <summary>
    /// Retains a reservation after the workspace has checked ownership and checkout-name uniqueness.
    /// </summary>
    internal WorkspaceRepository(Guid workspaceId, Guid repositoryId, string checkoutName)
    {
        WorkspaceId = workspaceId;
        RepositoryId = repositoryId;
        CheckoutName = checkoutName;
    }

    /// <summary>
    /// Identifies the workspace that reserved the checkout name.
    /// </summary>
    public Guid WorkspaceId { get; }

    /// <summary>
    /// Keeps the reservation tied to a repository across remote changes.
    /// </summary>
    public Guid RepositoryId { get; }

    /// <summary>
    /// Supplies a single directory segment to the checkout layout.
    /// </summary>
    public string CheckoutName { get; }

    /// <summary>
    /// Shares the case-insensitive checkout comparison with persistence.
    /// </summary>
    public string CheckoutNameKey => CheckoutName.ToUpperInvariant();
}
