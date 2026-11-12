namespace Epic.Labs.Workspace.Domain;

/// <summary>
/// Controls which repositories share a workspace checkout directory.
/// </summary>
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
    /// Exposes the checkout layout without allowing callers to change membership.
    /// </summary>
    public IReadOnlyCollection<WorkspaceRepository> Repositories => _repositories.Values;

    /// <summary>
    /// Creates a workspace with a stable organization and URL code.
    /// </summary>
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
    public void Rename(string name) => Name = ValidateName(name);

    /// <summary>
    /// Creates an Epic repository registration in this workspace.
    /// </summary>
    public GitRepository CreateRepository(string checkoutName, RepositoryOrigin origin = RepositoryOrigin.Local, string? shortName = null)
    {
        var repository = new GitRepository(Guid.NewGuid(), OrganizationId, origin, shortName);
        AssignRepository(repository, checkoutName);
        return repository;
    }

    /// <summary>
    /// Reserves a checkout name for an unassigned repository in the same organization.
    /// </summary>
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
    public bool UnassignRepository(GitRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (repository.Assignment is not { } assignment
            || !_repositories.TryGetValue(repository.Id, out var current)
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
