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
    /// True when the retained folder no longer passes the folder rule, so the workspace has no layout although a folder is stored.
    /// </summary>
    /// <remarks>Only a restored workspace can be in this state. Choosing or clearing the folder ends it.</remarks>
    public bool HasUnusableFolder { get; private set; }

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
    /// <exception cref="WorkspaceRuleException">An identity, code or display name is invalid.</exception>
    public Workspace(Guid id, Guid organizationId, string code, string name)
    {
        Id = WorkspaceGuard.Identity(id, nameof(id));
        OrganizationId = WorkspaceGuard.Identity(organizationId, nameof(organizationId));
        if (code is null || code.Length is < 1 or > 20
            || !code.All(static c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
        {
            throw new WorkspaceRuleException("Use 1 through 20 lowercase ASCII letters, digits or hyphens.", nameof(code));
        }

        Code = code;
        Name = ValidateName(name);
    }

    /// <summary>
    /// Changes the display name while preserving identity and URLs.
    /// </summary>
    /// <param name="name">A nonblank single-line name, trimmed and limited to 200 UTF-16 characters.</param>
    /// <exception cref="WorkspaceRuleException">The name is null, blank, too long or contains a control or line-separator character.</exception>
    public void Rename(string name) => Name = ValidateName(name);

    /// <summary>
    /// Chooses or replaces the folder that holds this workspace's managed repositories and worktrees.
    /// </summary>
    /// <param name="folder">A fully qualified local folder below a filesystem root, of at most 150 characters after normalization.</param>
    /// <exception cref="WorkspaceRuleException">The text is not a workspace folder by <see cref="WorkspaceLayout.TryCreate"/>. The folder that was chosen before stays.</exception>
    /// <remarks>
    /// Replacing the folder moves nothing. A managed checkout is derived from the folder and its
    /// checkout name, so it resolves below the new folder from then on. Whether another workspace
    /// uses an overlapping folder is decided by the use case, which knows the other workspaces.
    /// </remarks>
    public void ChooseFolder(string folder)
    {
        Layout = WorkspaceLayout.Create(folder);
        HasUnusableFolder = false;
    }

    /// <summary>
    /// Returns the workspace to having no folder.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A checkout of the workspace is managed, so its path derives from the folder. The folder stays.
    /// </exception>
    /// <remarks>External checkouts carry a path of their own and do not hold the folder.</remarks>
    public void ClearFolder()
    {
        if (_repositories.Values.Any(static assignment => assignment.Placement.IsManaged))
        {
            throw new InvalidOperationException(
                "This workspace has repositories in its folder. Delete them, or save the folder's new place, before you clear the folder.");
        }

        Layout = null;
        HasUnusableFolder = false;
    }

    /// <summary>
    /// Creates an Epic repository registration in this workspace.
    /// </summary>
    /// <param name="checkoutName">A portable directory segment admitted by <see cref="AssignRepository"/>.</param>
    /// <param name="origin">A defined repository provenance value.</param>
    /// <param name="shortName">A nonblank short label, or null when absent.</param>
    /// <param name="placement">Where the checkout lives, or null for a checkout without a path of its own.</param>
    /// <returns>A new repository already assigned to this workspace, with no remotes or branches.</returns>
    /// <exception cref="WorkspaceRuleException">The checkout name or short label is invalid.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The origin is undefined.</exception>
    /// <exception cref="InvalidOperationException">The checkout name is already reserved.</exception>
    public GitRepository CreateRepository(string checkoutName, RepositoryOrigin origin = RepositoryOrigin.Local, string? shortName = null,
        CheckoutPlacement? placement = null)
    {
        var repository = new GitRepository(Guid.NewGuid(), OrganizationId, origin, shortName);
        AssignRepository(repository, checkoutName, placement);
        return repository;
    }

    /// <summary>
    /// Reserves a checkout name for an unassigned repository in the same organization.
    /// </summary>
    /// <param name="repository">The non-null unassigned repository instance to update with this reservation.</param>
    /// <param name="checkoutName">One to 100 UTF-16 characters forming a portable directory segment, without leading or trailing spaces, a trailing period, device names or forbidden filename characters.</param>
    /// <param name="placement">
    /// Where the checkout lives. Null means <see cref="CheckoutPlacement.Managed"/>: the checkout has no path
    /// of its own and resolves below the workspace folder once one is chosen.
    /// </param>
    /// <exception cref="ArgumentNullException">The repository is null.</exception>
    /// <exception cref="WorkspaceRuleException">The checkout name is invalid.</exception>
    /// <exception cref="InvalidOperationException">Organizations differ, the repository is assigned, or the name is reserved after invariant uppercasing.</exception>
    /// <remarks>
    /// A folder is not required here, because a stored checkout without a path of its own may belong to a
    /// workspace that has no folder yet. Use <see cref="Link"/> for a clone in the workspace folder.
    /// </remarks>
    public void AssignRepository(GitRepository repository, string checkoutName, CheckoutPlacement? placement = null)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repository.OrganizationId != OrganizationId)
        {
            throw new InvalidOperationException("The repository belongs to a different organization.");
        }

        repository.EnsureOwner(Id);
        if (repository.Assignment is not null || _repositories.ContainsKey(repository.Id))
        {
            throw new InvalidOperationException("The repository already belongs to a workspace.");
        }

        WorkspaceGuard.CheckoutName(checkoutName);
        string checkoutNameKey = WorkspaceRepository.KeyOf(checkoutName);
        if (_repositories.Values.Any(item => item.CheckoutNameKey == checkoutNameKey))
        {
            throw new InvalidOperationException("The checkout name is already in use in this workspace.");
        }

        var assignment = new WorkspaceRepository(Id, repository.Id, checkoutName, placement ?? CheckoutPlacement.Managed);
        _repositories.Add(repository.Id, assignment);
        repository.SetAssignment(assignment);
    }

    /// <summary>
    /// Links a repository whose clone lives in the workspace folder, under <c>repos/&lt;checkout name&gt;</c>.
    /// </summary>
    /// <param name="repository">The non-null unassigned repository instance to update with this reservation.</param>
    /// <param name="checkoutName">A checkout name admitted by <see cref="AssignRepository"/> that does not start with a period.</param>
    /// <returns>The managed assignment.</returns>
    /// <exception cref="ArgumentNullException">The repository is null.</exception>
    /// <exception cref="WorkspaceRuleException">The checkout name is invalid or starts with a period.</exception>
    /// <exception cref="InvalidOperationException">
    /// No folder is chosen, organizations differ, the repository is assigned, or the name is reserved.
    /// Nothing changes in any of these cases.
    /// </exception>
    /// <remarks>
    /// A name that starts with a period is refused because Epic keeps its temporary folders under such
    /// names beside the clones, and the folder scan skips them. Whether the clone is on disk is judged by
    /// the use case.
    /// </remarks>
    public WorkspaceRepository Link(GitRepository repository, string checkoutName)
    {
        ArgumentNullException.ThrowIfNull(repository);
        RequireFolder();
        WorkspaceGuard.ManagedCheckoutName(checkoutName);
        AssignRepository(repository, checkoutName, CheckoutPlacement.Managed);
        return repository.Assignment!;
    }

    /// <summary>
    /// Moves the checkout of an assigned repository from its own path to the clone in the workspace folder.
    /// </summary>
    /// <param name="repositoryId">A repository assigned to this workspace with an external checkout.</param>
    /// <returns>The assignment, now managed. Its checkout name and repository identity are unchanged.</returns>
    /// <exception cref="InvalidOperationException">
    /// No folder is chosen, the repository is not assigned to this workspace, or its checkout is managed
    /// already. Nothing changes in any of these cases.
    /// </exception>
    /// <remarks>The external path is forgotten. Whether a matching clone is on disk is judged by the use case.</remarks>
    public WorkspaceRepository Adopt(Guid repositoryId)
    {
        RequireFolder();
        if (!_repositories.TryGetValue(repositoryId, out WorkspaceRepository? assignment))
        {
            throw new InvalidOperationException("This repository is not registered in the selected workspace.");
        }

        if (assignment.Placement.IsManaged)
        {
            throw new InvalidOperationException("This repository already uses the clone in the workspace folder.");
        }

        WorkspaceGuard.ManagedCheckoutName(assignment.CheckoutName);
        assignment.Place(CheckoutPlacement.Managed);
        return assignment;
    }

    /// <summary>
    /// Composes the path of a repository's checkout: its own path, or the managed path below the folder.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>
    /// The path, or null when the repository is not assigned to this workspace, or when the value that
    /// decides fails its rule. An external path is returned as given when it passes
    /// <see cref="CheckoutLocation.IsLocal"/>, and is never replaced by a path below the folder. A managed
    /// path needs a chosen folder and a checkout name that is one directory name.
    /// </returns>
    /// <remarks>
    /// A restored assignment is judged here on every call, because a retained path or name is not judged
    /// when it is restored. Nothing touches the filesystem.
    /// </remarks>
    public string? CheckoutPath(Guid repositoryId)
    {
        if (!_repositories.TryGetValue(repositoryId, out WorkspaceRepository? assignment))
        {
            return null;
        }

        if (assignment.Placement.ExternalPath is { } external)
        {
            return CheckoutLocation.IsLocal(external) ? external : null;
        }

        return Layout is not null && WorkspaceGuard.IsDirectoryName(assignment.CheckoutName)
            ? Layout.MainCheckoutPath(assignment.CheckoutName)
            : null;
    }

    /// <summary>
    /// Finds the assignment of one repository in this workspace.
    /// </summary>
    /// <param name="repositoryId">The repository identity.</param>
    /// <returns>The live assignment, or null when the repository is not assigned to this workspace.</returns>
    public WorkspaceRepository? FindAssignment(Guid repositoryId) => _repositories.GetValueOrDefault(repositoryId);

    /// <summary>
    /// Rebuilds a retained workspace before its assignments are restored.
    /// </summary>
    /// <param name="id">The retained workspace identity.</param>
    /// <param name="organizationId">The retained owning organization identity.</param>
    /// <param name="code">The retained URL code.</param>
    /// <param name="name">The retained display name.</param>
    /// <param name="folder">The folder exactly as storage holds it, or null when none is chosen.</param>
    /// <returns>
    /// The workspace without assignments. Its layout is null when no folder is stored, and also when the
    /// stored text no longer passes <see cref="WorkspaceLayout.TryCreate"/>; <see cref="HasUnusableFolder"/>
    /// tells the two apart.
    /// </returns>
    /// <exception cref="WorkspaceRuleException">An identity, the code or the display name is invalid.</exception>
    public static Workspace Restore(Guid id, Guid organizationId, string code, string name, string? folder)
    {
        var workspace = new Workspace(id, organizationId, code, name);
        workspace.Layout = WorkspaceLayout.TryCreate(folder);
        workspace.HasUnusableFolder = !string.IsNullOrWhiteSpace(folder) && workspace.Layout is null;
        return workspace;
    }

    /// <summary>
    /// Restores a retained assignment of this workspace on both sides.
    /// </summary>
    /// <param name="repository">The repository rebuilt from storage, without an assignment.</param>
    /// <param name="checkoutName">The checkout name exactly as storage holds it.</param>
    /// <param name="placement">The retained placement, from <see cref="CheckoutPlacement.Restore"/>.</param>
    /// <returns>The restored assignment.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">An assignment of this repository is already restored.</exception>
    /// <remarks>
    /// A retained assignment was judged when it was made and is not judged again, so a name that an
    /// older rule admitted still loads. Use this only to rebuild the workspace from storage before an edit.
    /// </remarks>
    public WorkspaceRepository RestoreAssignment(GitRepository repository, string checkoutName, CheckoutPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(checkoutName);
        ArgumentNullException.ThrowIfNull(placement);
        repository.EnsureOwner(Id);
        var assignment = new WorkspaceRepository(Id, repository.Id, checkoutName, placement);
        _repositories.Add(repository.Id, assignment);
        repository.SetAssignment(assignment);
        return assignment;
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

    private void RequireFolder()
    {
        if (Layout is null)
        {
            throw new InvalidOperationException("Choose a workspace folder in Settings first.");
        }
    }

    private static string ValidateName(string name)
    {
        WorkspaceGuard.Text(name, "Supply a nonblank workspace name.", nameof(name));
        var trimmed = name.Trim();
        if (trimmed.Length > 200 || name.Any(static c => char.IsControl(c) || c is '\u2028' or '\u2029'))
        {
            throw new WorkspaceRuleException("Use 1 through 200 characters on one line.", nameof(name));
        }

        return trimmed;
    }
}

/// <summary>
/// Holds the checkout name a workspace reserves for a repository, and where that checkout lives.
/// </summary>
public sealed class WorkspaceRepository
{
    /// <summary>
    /// Retains a reservation after the workspace has checked ownership and checkout-name uniqueness.
    /// </summary>
    internal WorkspaceRepository(Guid workspaceId, Guid repositoryId, string checkoutName, CheckoutPlacement placement)
    {
        WorkspaceId = workspaceId;
        RepositoryId = repositoryId;
        CheckoutName = checkoutName;
        Placement = placement;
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
    public string CheckoutNameKey => KeyOf(CheckoutName);

    /// <summary>
    /// Tells whether the checkout lives in the workspace folder or at a path of its own.
    /// </summary>
    public CheckoutPlacement Placement { get; private set; }

    /// <summary>
    /// Changes where the checkout lives after the workspace has admitted the change.
    /// </summary>
    internal void Place(CheckoutPlacement placement) => Placement = placement;

    /// <summary>
    /// Folds a checkout name to the key that decides whether two names collide in one workspace.
    /// </summary>
    /// <remarks>Invariant uppercasing, so names that differ only by case reserve the same directory.</remarks>
    internal static string KeyOf(string checkoutName) => checkoutName.ToUpperInvariant();
}
